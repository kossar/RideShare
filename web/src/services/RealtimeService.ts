import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from "@microsoft/signalr";
import type {
  ChatMessageModel,
  MatchStatusChangedEvent,
  NotificationModel,
  RideCheckInUpdatedEvent,
  RideLocationUpdatedEvent,
} from "../api/types";
import { RealtimeHubUrl } from "../configuration";
import { getUserIdFromToken } from "../helpers/authStorage";

export type RealtimeConnectionStatus = "disconnected" | "connecting" | "connected" | "reconnecting";

export type { MatchStatusChangedEvent, RideCheckInUpdatedEvent, RideLocationUpdatedEvent };

export const HUB_EVENTS = {
  ChatMessageReceived: "ChatMessageReceived",
  NotificationCreated: "NotificationCreated",
  MatchStatusChanged: "MatchStatusChanged",
  RideCheckInUpdated: "RideCheckInUpdated",
  RideLocationUpdated: "RideLocationUpdated",
} as const;

const RETRY_DELAY_MS = 15_000;
const RECONNECT_DELAYS_MS = [0, 2000, 5000, 10_000, 30_000];

class RealtimeServiceImpl {
  private connection: HubConnection | null = null;
  private currentJwt: string | null = null;
  private currentUserId: string | null = null;
  private status: RealtimeConnectionStatus = "disconnected";
  private startPromise: Promise<boolean> | null = null;
  private stopPromise: Promise<void> | null = null;
  private retryTimer: number | null = null;
  private generation = 0;

  private readonly notificationHandlers = new Set<(notification: NotificationModel) => void>();
  private readonly matchStatusHandlers = new Set<(event: MatchStatusChangedEvent) => void>();
  private readonly rideCheckInHandlers = new Set<(event: RideCheckInUpdatedEvent) => void>();
  private readonly rideLocationHandlers = new Set<(event: RideLocationUpdatedEvent) => void>();
  private readonly chatHandlers = new Map<string, Set<(message: ChatMessageModel) => void>>();
  private readonly rideJoinRefCounts = new Map<string, number>();
  private readonly rideJoinStates = new Map<string, boolean>();
  private readonly rideJoinListeners = new Map<string, Set<(joined: boolean) => void>>();
  private readonly statusListeners = new Set<(status: RealtimeConnectionStatus) => void>();
  private readonly reconnectedListeners = new Set<() => void>();

  getStatus(): RealtimeConnectionStatus {
    return this.status;
  }

  onStatusChange(handler: (status: RealtimeConnectionStatus) => void): () => void {
    this.statusListeners.add(handler);
    handler(this.status);
    return () => {
      this.statusListeners.delete(handler);
    };
  }

  onReconnected(handler: () => void): () => void {
    this.reconnectedListeners.add(handler);
    return () => {
      this.reconnectedListeners.delete(handler);
    };
  }

  subscribeNotifications(
    jwt: string,
    handler: (notification: NotificationModel) => void
  ): () => void {
    this.notificationHandlers.add(handler);
    void this.ensureConnected(jwt);
    return () => {
      this.notificationHandlers.delete(handler);
      this.releaseIfUnused();
    };
  }

  subscribeMatchStatusChanged(
    jwt: string,
    handler: (event: MatchStatusChangedEvent) => void
  ): () => void {
    this.matchStatusHandlers.add(handler);
    void this.ensureConnected(jwt);
    return () => {
      this.matchStatusHandlers.delete(handler);
      this.releaseIfUnused();
    };
  }

  subscribeRideCheckInUpdated(
    jwt: string,
    handler: (event: RideCheckInUpdatedEvent) => void
  ): () => void {
    this.rideCheckInHandlers.add(handler);
    void this.ensureConnected(jwt);
    return () => {
      this.rideCheckInHandlers.delete(handler);
      this.releaseIfUnused();
    };
  }

  subscribeRideLocationUpdated(
    jwt: string,
    handler: (event: RideLocationUpdatedEvent) => void
  ): () => void {
    this.rideLocationHandlers.add(handler);
    void this.ensureConnected(jwt);
    return () => {
      this.rideLocationHandlers.delete(handler);
      this.releaseIfUnused();
    };
  }

  subscribeRideChat(
    jwt: string,
    transportId: string,
    onMessage: (message: ChatMessageModel) => void,
    onJoinStateChange?: (joined: boolean) => void
  ): () => void {
    let messageSet = this.chatHandlers.get(transportId);
    if (!messageSet) {
      messageSet = new Set();
      this.chatHandlers.set(transportId, messageSet);
    }
    messageSet.add(onMessage);

    if (onJoinStateChange) {
      let joinSet = this.rideJoinListeners.get(transportId);
      if (!joinSet) {
        joinSet = new Set();
        this.rideJoinListeners.set(transportId, joinSet);
      }
      joinSet.add(onJoinStateChange);
      onJoinStateChange(this.rideJoinStates.get(transportId) ?? false);
    }

    const nextCount = (this.rideJoinRefCounts.get(transportId) ?? 0) + 1;
    this.rideJoinRefCounts.set(transportId, nextCount);

    void this.connectAndJoinRide(jwt, transportId);

    return () => {
      const handlers = this.chatHandlers.get(transportId);
      if (handlers) {
        handlers.delete(onMessage);
        if (handlers.size === 0) {
          this.chatHandlers.delete(transportId);
        }
      }

      if (onJoinStateChange) {
        const joinListeners = this.rideJoinListeners.get(transportId);
        if (joinListeners) {
          joinListeners.delete(onJoinStateChange);
          if (joinListeners.size === 0) {
            this.rideJoinListeners.delete(transportId);
          }
        }
      }

      const currentCount = this.rideJoinRefCounts.get(transportId) ?? 0;
      if (currentCount <= 1) {
        this.rideJoinRefCounts.delete(transportId);
        this.rideJoinStates.delete(transportId);
        if (this.connection?.state === HubConnectionState.Connected) {
          void this.connection.invoke("LeaveRide", transportId).catch(() => {});
        }
      } else {
        this.rideJoinRefCounts.set(transportId, currentCount - 1);
      }

      this.releaseIfUnused();
    };
  }

  async ensureConnected(jwt: string): Promise<boolean> {
    if (!jwt) {
      await this.stopConnection();
      return false;
    }

    const userId = getUserIdFromToken(jwt);
    const userChanged = this.currentUserId !== null && userId !== this.currentUserId;
    this.currentJwt = jwt;
    this.currentUserId = userId;

    let pendingStop: Promise<void> | null = null;
    if (userChanged && (this.connection || this.stopPromise)) {
      pendingStop = this.stopConnection();
    } else if (this.stopPromise) {
      pendingStop = this.stopPromise;
    } else if (
      this.connection &&
      this.connection.state !== HubConnectionState.Connected &&
      !this.startPromise
    ) {
      pendingStop = this.stopConnection();
    }

    if (pendingStop && !(await this.awaitStop(pendingStop))) {
      return this.joinExistingConnection();
    }

    if (this.connection?.state === HubConnectionState.Connected) {
      this.setStatus("connected");
      return true;
    }

    if (this.startPromise) {
      return this.startPromise;
    }

    this.clearRetryTimer();
    const activeGeneration = ++this.generation;
    const connection = this.buildConnection();
    this.connection = connection;
    this.setStatus("connecting");

    const promise = this.startConnection(connection, activeGeneration);
    this.startPromise = promise;
    return promise.finally(() => {
      if (this.startPromise === promise) {
        this.startPromise = null;
      }
    });
  }

  private async startConnection(
    connection: HubConnection,
    activeGeneration: number
  ): Promise<boolean> {
    try {
      await connection.start();
      if (activeGeneration !== this.generation || !this.hasActiveSubscribers()) {
        await connection.stop().catch(() => {});
        return false;
      }
      this.setStatus("connected");
      return true;
    } catch {
      if (activeGeneration === this.generation) {
        if (this.connection === connection) {
          this.connection = null;
        }
        this.setStatus("disconnected");
        this.scheduleRetry(activeGeneration);
      }
      return false;
    }
  }

  async reset(): Promise<void> {
    this.notificationHandlers.clear();
    this.matchStatusHandlers.clear();
    this.rideCheckInHandlers.clear();
    this.rideLocationHandlers.clear();
    this.chatHandlers.clear();
    this.rideJoinRefCounts.clear();
    this.rideJoinStates.clear();
    this.rideJoinListeners.clear();
    this.statusListeners.clear();
    this.reconnectedListeners.clear();
    this.currentJwt = null;
    this.currentUserId = null;
    await this.stopConnection();
  }

  private async connectAndJoinRide(jwt: string, transportId: string): Promise<void> {
    const connected = await this.ensureConnected(jwt);
    if (!connected || !this.rideJoinRefCounts.has(transportId)) {
      this.setRideJoined(transportId, false);
      return;
    }

    if (this.rideJoinStates.get(transportId) === true) {
      this.setRideJoined(transportId, true);
      return;
    }

    await this.invokeJoinRide(this.connection, transportId, this.generation);
  }

  private async invokeJoinRide(
    connection: HubConnection | null,
    transportId: string,
    activeGeneration: number
  ): Promise<void> {
    if (
      !connection ||
      connection.state !== HubConnectionState.Connected ||
      !this.rideJoinRefCounts.has(transportId)
    ) {
      this.setRideJoined(transportId, false);
      return;
    }

    try {
      await connection.invoke("JoinRide", transportId);
      if (activeGeneration === this.generation && this.rideJoinRefCounts.has(transportId)) {
        this.setRideJoined(transportId, true);
      }
    } catch {
      if (activeGeneration === this.generation) {
        this.setRideJoined(transportId, false);
      }
    }
  }

  private async rejoinActiveRides(
    connection: HubConnection,
    activeGeneration: number
  ): Promise<void> {
    const rideIds = Array.from(this.rideJoinRefCounts.keys());
    await Promise.all(
      rideIds.map((transportId) => this.invokeJoinRide(connection, transportId, activeGeneration))
    );
  }

  private buildConnection(): HubConnection {
    const connection = new HubConnectionBuilder()
      .withUrl(RealtimeHubUrl, {
        accessTokenFactory: () => this.currentJwt ?? "",
      })
      .withAutomaticReconnect(RECONNECT_DELAYS_MS)
      .configureLogging(LogLevel.None)
      .build();

    connection.on(HUB_EVENTS.ChatMessageReceived, (message: ChatMessageModel) => {
      if (this.connection !== connection) return;
      if (!message.transportId) return;
      const handlers = this.chatHandlers.get(message.transportId);
      if (!handlers) return;
      for (const handler of Array.from(handlers)) {
        handler(message);
      }
    });

    connection.on(HUB_EVENTS.NotificationCreated, (notification: NotificationModel) => {
      if (this.connection !== connection) return;
      for (const handler of Array.from(this.notificationHandlers)) {
        handler(notification);
      }
    });

    connection.on(HUB_EVENTS.MatchStatusChanged, (event: MatchStatusChangedEvent) => {
      if (this.connection !== connection) return;
      for (const handler of Array.from(this.matchStatusHandlers)) {
        handler(event);
      }
    });

    connection.on(HUB_EVENTS.RideCheckInUpdated, (event: RideCheckInUpdatedEvent) => {
      if (this.connection !== connection) return;
      for (const handler of Array.from(this.rideCheckInHandlers)) {
        handler(event);
      }
    });

    connection.on(HUB_EVENTS.RideLocationUpdated, (event: RideLocationUpdatedEvent) => {
      if (this.connection !== connection) return;
      for (const handler of Array.from(this.rideLocationHandlers)) {
        handler(event);
      }
    });

    connection.onreconnecting(() => {
      if (this.connection !== connection) return;
      this.resetAllRideJoinStates();
      this.setStatus("reconnecting");
    });

    connection.onreconnected(() => {
      if (this.connection !== connection) return;
      this.setStatus("connected");
      const activeGeneration = this.generation;
      void this.rejoinActiveRides(connection, activeGeneration).then(() => {
        if (activeGeneration !== this.generation) return;
        for (const listener of Array.from(this.reconnectedListeners)) {
          listener();
        }
      });
    });

    connection.onclose(() => {
      if (this.connection !== connection) return;
      this.connection = null;
      this.resetAllRideJoinStates();
      this.setStatus("disconnected");
      this.scheduleRetry(this.generation);
    });

    return connection;
  }

  private setStatus(nextStatus: RealtimeConnectionStatus): void {
    if (this.status === nextStatus) return;
    this.status = nextStatus;
    for (const listener of Array.from(this.statusListeners)) {
      listener(nextStatus);
    }
  }

  private setRideJoined(transportId: string, joined: boolean): void {
    this.rideJoinStates.set(transportId, joined);
    const listeners = this.rideJoinListeners.get(transportId);
    if (!listeners) return;
    for (const listener of Array.from(listeners)) {
      listener(joined);
    }
  }

  private resetAllRideJoinStates(): void {
    for (const transportId of Array.from(this.rideJoinRefCounts.keys())) {
      this.setRideJoined(transportId, false);
    }
  }

  private hasActiveSubscribers(): boolean {
    return (
      this.notificationHandlers.size > 0 ||
      this.matchStatusHandlers.size > 0 ||
      this.rideCheckInHandlers.size > 0 ||
      this.rideLocationHandlers.size > 0 ||
      this.chatHandlers.size > 0
    );
  }

  private releaseIfUnused(): void {
    if (!this.hasActiveSubscribers()) {
      void this.stopConnection();
    }
  }

  private clearRetryTimer(): void {
    if (this.retryTimer !== null && typeof window !== "undefined") {
      window.clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
  }

  private scheduleRetry(activeGeneration: number): void {
    if (
      typeof window === "undefined" ||
      !this.hasActiveSubscribers() ||
      !this.currentJwt ||
      this.retryTimer !== null
    ) {
      return;
    }

    this.retryTimer = window.setTimeout(() => {
      this.retryTimer = null;
      if (
        activeGeneration !== this.generation ||
        !this.hasActiveSubscribers() ||
        !this.currentJwt
      ) {
        return;
      }
      const connectPromise = this.ensureConnected(this.currentJwt);
      const retryGeneration = this.generation;
      void connectPromise.then(async (connected) => {
        if (!connected || retryGeneration !== this.generation) {
          return;
        }
        if (this.connection) {
          await this.rejoinActiveRides(this.connection, retryGeneration);
        }
        if (retryGeneration !== this.generation) {
          return;
        }
        for (const listener of Array.from(this.reconnectedListeners)) {
          listener();
        }
      });
    }, RETRY_DELAY_MS);
  }

  private async awaitStop(stopPromise: Promise<void>): Promise<boolean> {
    const expectedGeneration = this.generation;
    await stopPromise;
    return this.generation === expectedGeneration;
  }

  private joinExistingConnection(): Promise<boolean> | boolean {
    if (this.connection?.state === HubConnectionState.Connected) {
      this.setStatus("connected");
      return true;
    }
    return this.startPromise ?? false;
  }

  private async stopConnection(): Promise<void> {
    this.generation += 1;
    this.clearRetryTimer();
    this.startPromise = null;
    const existing = this.connection;
    this.connection = null;
    this.resetAllRideJoinStates();
    this.setStatus("disconnected");

    const previousStop = this.stopPromise;
    const stopWork = (async () => {
      if (previousStop) {
        await previousStop.catch(() => {});
      }
      if (existing) {
        await existing.stop().catch(() => {});
      }
    })();
    this.stopPromise = stopWork;
    try {
      await stopWork;
    } finally {
      if (this.stopPromise === stopWork) {
        this.stopPromise = null;
      }
    }
  }
}

export const RealtimeService = new RealtimeServiceImpl();
