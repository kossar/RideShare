import {
  HttpError,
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
import { getUserIdFromToken, isJwtExpired } from "../helpers/authStorage";
import {
  normalizeTokenRefreshResult,
  type TokenRefreshHandler,
  type TokenRefreshResult,
} from "./BaseService";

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

function isUnauthorizedSignalRError(err: unknown): boolean {
  if (!err) return false;
  if (err instanceof HttpError && err.statusCode === 401) {
    return true;
  }
  if (typeof err === "object") {
    const record = err as { statusCode?: unknown; status?: unknown };
    if (record.statusCode === 401 || record.status === 401) {
      return true;
    }
  }
  const message = err instanceof Error ? err.message : typeof err === "string" ? err : "";
  return /status code ['"]?401['"]?|negotiate ['"]?401['"]?|\bhttp\s+401\b|\b401\s+unauthorized\b|\bunauthorized\b/i.test(
    message
  );
}

class RealtimeServiceImpl {
  private connection: HubConnection | null = null;
  private currentJwt: string | null = null;
  private currentUserId: string | null = null;
  private status: RealtimeConnectionStatus = "disconnected";
  private startPromise: Promise<boolean> | null = null;
  private retryPromise: Promise<boolean> | null = null;
  private stopPromise: Promise<void> | null = null;
  private retryTimer: number | null = null;
  private generation = 0;
  private onTokenRefresh?: TokenRefreshHandler;
  private onUnauthorized?: () => void;
  private refreshPromise: Promise<TokenRefreshResult> | null = null;
  private needsRefreshBeforeConnect = false;
  private pendingReconnectRecovery = false;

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

  setTokenRefreshHandler(handler?: TokenRefreshHandler): void {
    this.onTokenRefresh = handler;
    this.refreshPromise = null;
  }

  setUnauthorizedHandler(handler?: () => void): void {
    this.onUnauthorized = handler;
  }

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
      this.currentJwt = null;
      this.currentUserId = null;
      this.needsRefreshBeforeConnect = false;
      await this.stopConnection();
      return false;
    }

    const userId = getUserIdFromToken(jwt);
    const userChanged = this.currentUserId !== null && userId !== this.currentUserId;
    if (jwt !== this.currentJwt) {
      this.needsRefreshBeforeConnect = false;
    }
    this.currentJwt = jwt;
    this.currentUserId = userId;

    let pendingStop: Promise<void> | null = null;
    if (
      userChanged &&
      (this.connection || this.stopPromise || this.startPromise || this.retryPromise)
    ) {
      pendingStop = this.stopConnection();
    } else if (this.stopPromise) {
      pendingStop = this.stopPromise;
    } else if (
      this.connection &&
      this.connection.state !== HubConnectionState.Connected &&
      this.connection.state !== HubConnectionState.Reconnecting &&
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

    if (this.connection?.state === HubConnectionState.Reconnecting) {
      this.setStatus("reconnecting");
      return false;
    }

    if (this.retryPromise) {
      return this.retryPromise;
    }

    if (this.startPromise) {
      return this.startPromise;
    }

    this.clearRetryTimer();
    const activeGeneration = ++this.generation;
    const promise = this.connectWithGeneration(activeGeneration);
    this.startPromise = promise;
    return promise.finally(() => {
      if (this.startPromise === promise) {
        this.startPromise = null;
      }
    });
  }

  private async connectWithGeneration(activeGeneration: number): Promise<boolean> {
    this.setStatus("connecting");

    if (this.shouldRefreshBeforeConnect()) {
      const jwtBeforeRefresh = this.currentJwt;
      const refreshResult = await this.runSingleFlightRefresh();
      if (
        activeGeneration !== this.generation ||
        !this.hasActiveSubscribers() ||
        !this.currentJwt
      ) {
        return false;
      }
      if (refreshResult.status === "aborted") {
        if (this.currentJwt !== jwtBeforeRefresh && !isJwtExpired(this.currentJwt)) {
          this.needsRefreshBeforeConnect = false;
        } else {
          this.setStatus("disconnected");
          this.scheduleRetry(activeGeneration);
          return false;
        }
      } else if (refreshResult.status === "rejected") {
        this.handleTerminalAuthRejection(activeGeneration);
        return false;
      } else if (refreshResult.status === "transient_error") {
        this.setStatus("disconnected");
        this.scheduleRetry(activeGeneration);
        return false;
      }
    }

    if (activeGeneration !== this.generation || !this.hasActiveSubscribers() || !this.currentJwt) {
      return false;
    }

    const connection = this.buildConnection();
    this.connection = connection;
    return this.startConnection(connection, activeGeneration, true);
  }

  private async startConnection(
    connection: HubConnection,
    activeGeneration: number,
    allow401RefreshRetry = true
  ): Promise<boolean> {
    const startedWithJwt = this.currentJwt;
    try {
      await connection.start();
      if (activeGeneration !== this.generation || !this.hasActiveSubscribers()) {
        await connection.stop().catch(() => {});
        return false;
      }
      this.needsRefreshBeforeConnect = false;
      this.setStatus("connected");
      if (this.pendingReconnectRecovery) {
        this.pendingReconnectRecovery = false;
        await this.rejoinActiveRides(connection, activeGeneration);
        if (activeGeneration !== this.generation || this.connection !== connection) {
          return false;
        }
        for (const listener of Array.from(this.reconnectedListeners)) {
          listener();
        }
      }
      return true;
    } catch (err) {
      if (activeGeneration !== this.generation) {
        return false;
      }
      if (this.connection === connection) {
        this.connection = null;
      }

      if (isUnauthorizedSignalRError(err) && this.onTokenRefresh) {
        if (
          allow401RefreshRetry &&
          this.hasActiveSubscribers() &&
          this.currentJwt &&
          this.currentJwt !== startedWithJwt &&
          !isJwtExpired(this.currentJwt)
        ) {
          this.needsRefreshBeforeConnect = false;
          const nextConnection = this.buildConnection();
          this.connection = nextConnection;
          return this.startConnection(nextConnection, activeGeneration, false);
        }

        this.needsRefreshBeforeConnect = true;
        if (allow401RefreshRetry && this.hasActiveSubscribers() && this.currentJwt) {
          const refreshResult = await this.runSingleFlightRefresh();
          if (
            activeGeneration !== this.generation ||
            !this.hasActiveSubscribers() ||
            !this.currentJwt
          ) {
            return false;
          }
          if (refreshResult.status === "rejected") {
            this.handleTerminalAuthRejection(activeGeneration);
            return false;
          }
          if (refreshResult.status === "aborted") {
            if (this.currentJwt !== startedWithJwt && !isJwtExpired(this.currentJwt)) {
              this.needsRefreshBeforeConnect = false;
              const nextConnection = this.buildConnection();
              this.connection = nextConnection;
              return this.startConnection(nextConnection, activeGeneration, false);
            }
            this.setStatus("disconnected");
            this.scheduleRetry(activeGeneration);
            return false;
          }
          if (
            refreshResult.status === "refreshed" &&
            this.currentJwt &&
            this.currentJwt !== startedWithJwt
          ) {
            const nextConnection = this.buildConnection();
            this.connection = nextConnection;
            return this.startConnection(nextConnection, activeGeneration, false);
          }
        }
      }

      this.setStatus("disconnected");
      this.scheduleRetry(activeGeneration);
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
    this.onTokenRefresh = undefined;
    this.onUnauthorized = undefined;
    this.refreshPromise = null;
    this.needsRefreshBeforeConnect = false;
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
        accessTokenFactory: () => {
          if (this.shouldRefreshBeforeConnect()) {
            return this.resolveAccessTokenForFactory();
          }
          return this.currentJwt ?? "";
        },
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
      this.pendingReconnectRecovery = false;
      this.setStatus("connected");
      const activeGeneration = this.generation;
      void this.rejoinActiveRides(connection, activeGeneration).then(() => {
        if (activeGeneration !== this.generation || this.connection !== connection) return;
        for (const listener of Array.from(this.reconnectedListeners)) {
          listener();
        }
      });
    });

    connection.onclose((error) => {
      if (this.connection !== connection) return;
      this.connection = null;
      this.resetAllRideJoinStates();
      if (isUnauthorizedSignalRError(error)) {
        this.needsRefreshBeforeConnect = true;
      }
      if (this.hasActiveSubscribers()) {
        this.pendingReconnectRecovery = true;
      }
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

  private shouldRefreshBeforeConnect(): boolean {
    return Boolean(
      this.onTokenRefresh &&
      this.currentJwt &&
      (this.needsRefreshBeforeConnect || isJwtExpired(this.currentJwt))
    );
  }

  private async runSingleFlightRefresh(): Promise<TokenRefreshResult> {
    if (!this.onTokenRefresh) {
      return { status: "rejected" };
    }
    if (!this.refreshPromise) {
      const startGeneration = this.generation;
      const startedForJwt = this.currentJwt;
      const startedForUserId = this.currentUserId;
      const promise = (async (): Promise<TokenRefreshResult> => {
        try {
          const normalized = normalizeTokenRefreshResult(await this.onTokenRefresh!());
          if (
            startGeneration !== this.generation ||
            !this.currentJwt ||
            !this.hasActiveSubscribers()
          ) {
            return { status: "aborted" };
          }

          const currentUserId = getUserIdFromToken(this.currentJwt);
          if (startedForUserId !== null && currentUserId !== startedForUserId) {
            return { status: "aborted" };
          }

          if (normalized.status === "refreshed") {
            const refreshedUserId = getUserIdFromToken(normalized.token);
            if (
              startedForUserId !== null &&
              refreshedUserId !== null &&
              refreshedUserId !== startedForUserId
            ) {
              return { status: "aborted" };
            }
            if (
              this.currentJwt === startedForJwt ||
              isJwtExpired(this.currentJwt) ||
              this.needsRefreshBeforeConnect
            ) {
              this.currentJwt = normalized.token;
              this.currentUserId = refreshedUserId ?? currentUserId;
              this.needsRefreshBeforeConnect = false;
            }
            return normalized;
          }

          if (
            normalized.status === "rejected" &&
            this.currentJwt !== startedForJwt &&
            !isJwtExpired(this.currentJwt)
          ) {
            return { status: "aborted" };
          }

          return normalized;
        } catch {
          if (
            startGeneration !== this.generation ||
            !this.currentJwt ||
            !this.hasActiveSubscribers()
          ) {
            return { status: "aborted" };
          }
          return { status: "transient_error" };
        }
      })().finally(() => {
        if (this.refreshPromise === promise) {
          this.refreshPromise = null;
        }
      });
      this.refreshPromise = promise;
    }
    return this.refreshPromise;
  }

  private async resolveAccessTokenForFactory(): Promise<string> {
    const activeGeneration = this.generation;
    const jwtBeforeRefresh = this.currentJwt;
    const result = await this.runSingleFlightRefresh();
    if (activeGeneration !== this.generation || !this.hasActiveSubscribers()) {
      return "";
    }
    if (result.status === "refreshed") {
      return result.token;
    }
    if (result.status === "rejected") {
      this.handleTerminalAuthRejection(activeGeneration);
      return "";
    }
    if (result.status === "aborted") {
      if (
        this.currentJwt &&
        this.currentJwt !== jwtBeforeRefresh &&
        !isJwtExpired(this.currentJwt)
      ) {
        this.needsRefreshBeforeConnect = false;
        return this.currentJwt;
      }
      return "";
    }
    return this.currentJwt ?? "";
  }

  private handleTerminalAuthRejection(expectedGeneration: number): void {
    if (expectedGeneration !== this.generation) {
      return;
    }
    this.needsRefreshBeforeConnect = false;
    this.currentJwt = null;
    this.currentUserId = null;
    void this.stopConnection();
    this.onUnauthorized?.();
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

    this.pendingReconnectRecovery = true;
    this.retryTimer = window.setTimeout(() => {
      this.retryTimer = null;
      void this.executeRetry(activeGeneration);
    }, RETRY_DELAY_MS);
  }

  private async executeRetry(activeGeneration: number): Promise<void> {
    if (activeGeneration !== this.generation || !this.hasActiveSubscribers() || !this.currentJwt) {
      return;
    }

    let resolveRetry!: (connected: boolean) => void;
    const retryWork = new Promise<boolean>((resolve) => {
      resolveRetry = resolve;
    });
    this.retryPromise = retryWork;
    let connected = false;

    try {
      if (this.shouldRefreshBeforeConnect()) {
        const jwtBeforeRefresh = this.currentJwt;
        const refreshResult = await this.runSingleFlightRefresh();
        if (
          activeGeneration !== this.generation ||
          !this.hasActiveSubscribers() ||
          !this.currentJwt
        ) {
          return;
        }
        if (refreshResult.status === "aborted") {
          if (this.currentJwt !== jwtBeforeRefresh && !isJwtExpired(this.currentJwt)) {
            this.needsRefreshBeforeConnect = false;
          } else {
            this.setStatus("disconnected");
            this.scheduleRetry(activeGeneration);
            return;
          }
        } else if (refreshResult.status === "rejected") {
          this.handleTerminalAuthRejection(activeGeneration);
          return;
        } else if (refreshResult.status === "transient_error") {
          this.setStatus("disconnected");
          this.scheduleRetry(activeGeneration);
          return;
        }
      }

      if (this.retryPromise === retryWork) {
        this.retryPromise = null;
      }
      connected = await this.ensureConnected(this.currentJwt);
    } finally {
      if (this.retryPromise === retryWork) {
        this.retryPromise = null;
      }
      resolveRetry(connected);
    }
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
    if (this.connection?.state === HubConnectionState.Reconnecting) {
      this.setStatus("reconnecting");
      return false;
    }
    return this.retryPromise ?? this.startPromise ?? false;
  }

  private async stopConnection(): Promise<void> {
    this.generation += 1;
    this.clearRetryTimer();
    this.startPromise = null;
    this.retryPromise = null;
    this.pendingReconnectRecovery = false;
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
