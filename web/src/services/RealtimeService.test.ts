import { HttpError, HubConnectionState } from "@microsoft/signalr";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { HUB_EVENTS, RealtimeService } from "./RealtimeService";

type HubHandler = (...args: unknown[]) => void;

const mockHub = vi.hoisted(() => {
  const createConnection = () => {
    const handlers = new Map<string, HubHandler>();
    let onReconnecting: (() => void) | undefined;
    let onReconnected: (() => void) | undefined;
    let onClose: (() => void) | undefined;

    const connection = {
      state: "Disconnected" as unknown as HubConnectionState,
      start: vi.fn(async () => {
        connection.state = HubConnectionState.Connected;
      }),
      stop: vi.fn(async () => {
        connection.state = HubConnectionState.Disconnected;
      }),
      invoke: vi.fn(async () => {}),
      on: vi.fn((event: string, cb: HubHandler) => {
        handlers.set(event, cb);
      }),
      onreconnecting: vi.fn((cb: () => void) => {
        onReconnecting = cb;
      }),
      onreconnected: vi.fn((cb: () => void) => {
        onReconnected = cb;
      }),
      onclose: vi.fn((cb: () => void) => {
        onClose = cb;
      }),
    };

    const reset = () => {
      handlers.clear();
      onReconnecting = undefined;
      onReconnected = undefined;
      onClose = undefined;
      connection.state = HubConnectionState.Disconnected;
      connection.start.mockReset().mockImplementation(async () => {
        connection.state = HubConnectionState.Connected;
      });
      connection.stop.mockReset().mockImplementation(async () => {
        connection.state = HubConnectionState.Disconnected;
      });
      connection.invoke.mockReset().mockResolvedValue(undefined);
      connection.on.mockClear();
      connection.onreconnecting.mockClear();
      connection.onreconnected.mockClear();
      connection.onclose.mockClear();
    };

    return {
      connection,
      handlers,
      triggerReconnecting: () => {
        connection.state = HubConnectionState.Reconnecting;
        onReconnecting?.();
      },
      triggerReconnected: () => {
        connection.state = HubConnectionState.Connected;
        onReconnected?.();
      },
      triggerClose: () => {
        connection.state = HubConnectionState.Disconnected;
        onClose?.();
      },
      emit: (event: string, ...args: unknown[]) => {
        handlers.get(event)?.(...args);
      },
      reset,
    };
  };

  const defaultConnection = createConnection();
  type MockConnectionHandle = ReturnType<typeof createConnection>;
  const queuedConnections: MockConnectionHandle[] = [];

  return {
    connection: defaultConnection.connection,
    handlers: defaultConnection.handlers,
    withUrl: vi.fn(),
    withAutomaticReconnect: vi.fn(),
    configureLogging: vi.fn(),
    createConnection,
    enqueueConnections: (...conns: MockConnectionHandle[]) => {
      queuedConnections.push(...conns);
    },
    nextConnection: () => queuedConnections.shift()?.connection ?? defaultConnection.connection,
    triggerReconnecting: defaultConnection.triggerReconnecting,
    triggerReconnected: defaultConnection.triggerReconnected,
    triggerClose: defaultConnection.triggerClose,
    reset: () => {
      queuedConnections.length = 0;
      defaultConnection.reset();
    },
  };
});

vi.mock("@microsoft/signalr", async () => {
  const actual = await vi.importActual<typeof import("@microsoft/signalr")>("@microsoft/signalr");
  class MockHubConnectionBuilder {
    withUrl(...args: unknown[]) {
      mockHub.withUrl(...args);
      return this;
    }
    withAutomaticReconnect(...args: unknown[]) {
      mockHub.withAutomaticReconnect(...args);
      return this;
    }
    configureLogging(...args: unknown[]) {
      mockHub.configureLogging(...args);
      return this;
    }
    build() {
      return mockHub.nextConnection();
    }
  }
  return {
    ...actual,
    HubConnectionBuilder: MockHubConnectionBuilder,
  };
});

describe("RealtimeService", () => {
  beforeEach(async () => {
    vi.useRealTimers();
    await RealtimeService.reset();
    mockHub.reset();
  });

  it("connects with automatic reconnect, dispatches notifications, and disconnects on last unsubscribe", async () => {
    const received: unknown[] = [];
    const statuses: string[] = [];
    const unsubStatus = RealtimeService.onStatusChange((s) => statuses.push(s));
    const unsubNotif = RealtimeService.subscribeNotifications("jwt-1", (n) => received.push(n));

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    expect(mockHub.withAutomaticReconnect).toHaveBeenCalled();
    expect(statuses).toContain("connected");

    mockHub.handlers.get(HUB_EVENTS.NotificationCreated)?.({
      id: "notif-1",
      type: "OfferReceived",
      title: "New offer",
      body: "Driver offered a ride",
      isRead: false,
    });
    expect(received).toHaveLength(1);

    unsubNotif();
    unsubStatus();
    await vi.waitFor(() => {
      expect(mockHub.connection.stop).toHaveBeenCalledTimes(1);
    });
  });

  it("joins ride group, handles unauthorized join rejection, and re-joins on reconnect", async () => {
    const joinStates: boolean[] = [];
    const messages: unknown[] = [];

    mockHub.connection.invoke.mockRejectedValueOnce(new Error("Forbidden"));
    const unsubForbidden = RealtimeService.subscribeRideChat(
      "jwt-bystander",
      "tr-forbidden",
      (m) => messages.push(m),
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-forbidden");
    });
    expect(joinStates[joinStates.length - 1]).toBe(false);
    unsubForbidden();

    mockHub.connection.invoke.mockResolvedValue(undefined);
    const joinStatesAllowed: boolean[] = [];
    const unsubAllowed = RealtimeService.subscribeRideChat(
      "jwt-participant",
      "tr-1",
      (m) => messages.push(m),
      (joined) => joinStatesAllowed.push(joined)
    );

    await vi.waitFor(() => {
      expect(joinStatesAllowed[joinStatesAllowed.length - 1]).toBe(true);
    });

    mockHub.handlers.get(HUB_EVENTS.ChatMessageReceived)?.({
      id: "msg-1",
      transportId: "tr-1",
      senderId: "u-other",
      senderName: "Kaur",
      content: "Tere!",
      createdAt: "2026-12-08T10:00:00Z",
      isOwnMessage: false,
    });
    expect(messages).toHaveLength(1);

    mockHub.triggerReconnecting();
    expect(joinStatesAllowed[joinStatesAllowed.length - 1]).toBe(false);

    mockHub.triggerReconnected();
    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-1");
      expect(joinStatesAllowed[joinStatesAllowed.length - 1]).toBe(true);
    });

    unsubAllowed();
    expect(mockHub.connection.invoke).toHaveBeenCalledWith("LeaveRide", "tr-1");
  });

  it("falls back cleanly to disconnected status when hub connection start fails", async () => {
    mockHub.connection.start.mockRejectedValueOnce(new Error("WebSocket unavailable"));
    const statuses: string[] = [];
    const unsubStatus = RealtimeService.onStatusChange((s) => statuses.push(s));
    const unsubNotif = RealtimeService.subscribeNotifications("jwt-offline", () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    expect(RealtimeService.getStatus()).toBe("disconnected");
    expect(statuses[statuses.length - 1]).toBe("disconnected");

    unsubNotif();
    unsubStatus();
  });

  it("reads the latest currentJwt when scheduleRetry timer executes instead of reusing a stale token", async () => {
    vi.useFakeTimers();

    const makeJwt = (userId: string, jti: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId, jti }))}.sig`;
    const jwtStale = makeJwt("u-1", "stale");
    const jwtFresh = makeJwt("u-1", "fresh");

    const ensureConnectedSpy = vi.spyOn(RealtimeService, "ensureConnected");
    const unsubNotif = RealtimeService.subscribeNotifications(jwtStale, () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    ensureConnectedSpy.mockClear();
    mockHub.triggerClose();

    (RealtimeService as unknown as { currentJwt: string }).currentJwt = jwtFresh;

    await vi.advanceTimersByTimeAsync(15_000);

    expect(ensureConnectedSpy).toHaveBeenCalledWith(jwtFresh);
    expect(ensureConnectedSpy).not.toHaveBeenCalledWith(jwtStale);
    const urlOptions = mockHub.withUrl.mock.calls[mockHub.withUrl.mock.calls.length - 1]?.[1] as
      { accessTokenFactory?: () => string } | undefined;
    expect(urlOptions?.accessTokenFactory?.()).toBe(jwtFresh);

    unsubNotif();
  });

  it("rejoins active ride groups and fires onReconnected after onclose and 15s scheduleRetry reconnect", async () => {
    vi.useFakeTimers();

    const onReconnected = vi.fn();
    const joinStates: boolean[] = [];
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(
      "jwt-participant",
      "tr-retry-close",
      () => {},
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-retry-close");
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);

    mockHub.connection.invoke.mockClear();
    onReconnected.mockClear();
    mockHub.triggerClose();

    expect(RealtimeService.getStatus()).toBe("disconnected");
    expect(joinStates[joinStates.length - 1]).toBe(false);

    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-retry-close");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);

    unsubRide();
    unsubReconnected();
  });

  it("rejoins active ride groups and fires onReconnected after failed start and 15s scheduleRetry reconnect", async () => {
    vi.useFakeTimers();

    mockHub.connection.start.mockRejectedValueOnce(new Error("WebSocket unavailable"));
    const onReconnected = vi.fn();
    const joinStates: boolean[] = [];
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(
      "jwt-participant",
      "tr-retry-start-fail",
      () => {},
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });
    expect(RealtimeService.getStatus()).toBe("disconnected");
    expect(mockHub.connection.invoke).not.toHaveBeenCalledWith("JoinRide", "tr-retry-start-fail");
    expect(onReconnected).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-retry-start-fail");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);

    unsubRide();
    unsubReconnected();
  });

  it("skips rejoinActiveRides and reconnectedListeners if stopConnection or reset is called during in-flight retry", async () => {
    vi.useFakeTimers();

    const onReconnected = vi.fn();
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat("jwt-participant", "tr-inflight", () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-inflight");
    });

    mockHub.connection.invoke.mockClear();
    onReconnected.mockClear();

    let resolveRetryStart!: () => void;
    mockHub.connection.start.mockImplementationOnce(
      () =>
        new Promise<void>((resolve) => {
          resolveRetryStart = () => {
            mockHub.connection.state = HubConnectionState.Connected;
            resolve();
          };
        })
    );

    mockHub.triggerClose();
    await vi.advanceTimersByTimeAsync(15_000);

    expect(mockHub.connection.start).toHaveBeenCalledTimes(2);

    // Calling ensureConnected("") triggers stopConnection() while preserving listeners/refcounts
    await RealtimeService.ensureConnected("");
    resolveRetryStart();
    await vi.advanceTimersByTimeAsync(0);

    expect(mockHub.connection.invoke).not.toHaveBeenCalledWith("JoinRide", "tr-inflight");
    expect(onReconnected).not.toHaveBeenCalled();

    // Also verify reset() during an in-flight retry skips rejoin and listeners
    await RealtimeService.reset();
    mockHub.reset();

    const onReconnectedAfterReset = vi.fn();
    RealtimeService.onReconnected(onReconnectedAfterReset);
    RealtimeService.subscribeRideChat("jwt-participant", "tr-inflight-reset", () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-inflight-reset");
    });

    mockHub.connection.invoke.mockClear();
    onReconnectedAfterReset.mockClear();

    let resolveResetRetryStart!: () => void;
    mockHub.connection.start.mockImplementationOnce(
      () =>
        new Promise<void>((resolve) => {
          resolveResetRetryStart = () => {
            mockHub.connection.state = HubConnectionState.Connected;
            resolve();
          };
        })
    );

    mockHub.triggerClose();
    await vi.advanceTimersByTimeAsync(15_000);

    expect(mockHub.connection.start).toHaveBeenCalledTimes(2);

    await RealtimeService.reset();
    resolveResetRetryStart();
    await vi.advanceTimersByTimeAsync(0);

    expect(mockHub.connection.invoke).not.toHaveBeenCalledWith("JoinRide", "tr-inflight-reset");
    expect(onReconnectedAfterReset).not.toHaveBeenCalled();

    unsubRide();
    unsubReconnected();
  });

  it("stops a Reconnecting HubConnection before replacing it on user switch and ignores stale HUB_EVENTS from the old connection", async () => {
    const makeJwt = (userId: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId }))}.sig`;
    const jwtUser1 = makeJwt("u-1");
    const jwtUser2 = makeJwt("u-2");

    const conn1 = mockHub.createConnection();
    const conn2 = mockHub.createConnection();
    mockHub.enqueueConnections(conn1, conn2);

    const callOrder: string[] = [];
    conn1.connection.stop.mockImplementation(async () => {
      callOrder.push("conn1.stop");
      conn1.connection.state = HubConnectionState.Disconnected;
    });
    conn2.connection.start.mockImplementation(async () => {
      callOrder.push("conn2.start");
      conn2.connection.state = HubConnectionState.Connected;
    });

    const notifications: unknown[] = [];
    const matchEvents: unknown[] = [];
    const chatMessages: unknown[] = [];

    const unsubNotif = RealtimeService.subscribeNotifications(jwtUser1, (n) =>
      notifications.push(n)
    );
    const unsubMatch = RealtimeService.subscribeMatchStatusChanged(jwtUser1, (e) =>
      matchEvents.push(e)
    );
    const unsubChat = RealtimeService.subscribeRideChat(jwtUser1, "tr-reconnecting", (m) =>
      chatMessages.push(m)
    );

    await vi.waitFor(() => {
      expect(conn1.connection.start).toHaveBeenCalledTimes(1);
      expect(conn1.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-reconnecting");
    });
    await Promise.resolve();

    conn1.triggerReconnecting();
    expect(conn1.connection.state).toBe(HubConnectionState.Reconnecting);
    expect(RealtimeService.getStatus()).toBe("reconnecting");

    const connected = await RealtimeService.ensureConnected(jwtUser2);
    expect(connected).toBe(true);
    expect(conn1.connection.stop).toHaveBeenCalledTimes(1);
    expect(conn1.connection.state).toBe(HubConnectionState.Disconnected);
    expect(conn2.connection.start).toHaveBeenCalledTimes(1);
    expect(conn2.connection.state).toBe(HubConnectionState.Connected);
    expect(callOrder).toEqual(["conn1.stop", "conn2.start"]);

    // Stale HUB_EVENTS fired on the old connection must be ignored
    conn1.emit(HUB_EVENTS.ChatMessageReceived, {
      id: "msg-stale",
      transportId: "tr-reconnecting",
      senderId: "u-other",
      senderName: "Kaur",
      content: "Stale message",
      createdAt: "2026-12-13T05:00:00Z",
      isOwnMessage: false,
    });
    conn1.emit(HUB_EVENTS.NotificationCreated, {
      id: "notif-stale",
      type: "OfferReceived",
      title: "Stale",
      body: "Stale notification",
      isRead: false,
    });
    conn1.emit(HUB_EVENTS.MatchStatusChanged, {
      transportId: "tr-reconnecting",
      status: "Accepted",
    });

    expect(chatMessages).toHaveLength(0);
    expect(notifications).toHaveLength(0);
    expect(matchEvents).toHaveLength(0);

    // Events on the active replacement connection must be delivered once
    conn2.emit(HUB_EVENTS.ChatMessageReceived, {
      id: "msg-fresh",
      transportId: "tr-reconnecting",
      senderId: "u-other",
      senderName: "Kaur",
      content: "Fresh message",
      createdAt: "2026-12-13T05:01:00Z",
      isOwnMessage: false,
    });
    conn2.emit(HUB_EVENTS.NotificationCreated, {
      id: "notif-fresh",
      type: "OfferReceived",
      title: "Fresh",
      body: "Fresh notification",
      isRead: false,
    });
    conn2.emit(HUB_EVENTS.MatchStatusChanged, {
      transportId: "tr-reconnecting",
      status: "Accepted",
    });

    expect(chatMessages).toHaveLength(1);
    expect(notifications).toHaveLength(1);
    expect(matchEvents).toHaveLength(1);

    unsubChat();
    unsubMatch();
    unsubNotif();
  });

  it("coalesces concurrent ensureConnected calls while stopping a Reconnecting connection on user switch", async () => {
    const makeJwt = (userId: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId }))}.sig`;
    const jwtUser1 = makeJwt("u-1");
    const jwtUser2 = makeJwt("u-2");

    const conn1 = mockHub.createConnection();
    const conn2 = mockHub.createConnection();
    const conn3 = mockHub.createConnection();
    mockHub.enqueueConnections(conn1, conn2, conn3);

    let resolveStop!: () => void;
    conn1.connection.stop.mockImplementation(
      () =>
        new Promise<void>((resolve) => {
          resolveStop = () => {
            conn1.connection.state = HubConnectionState.Disconnected;
            resolve();
          };
        })
    );

    const unsubNotif = RealtimeService.subscribeNotifications(jwtUser1, () => {});
    await vi.waitFor(() => {
      expect(conn1.connection.start).toHaveBeenCalledTimes(1);
      expect(RealtimeService.getStatus()).toBe("connected");
    });
    await Promise.resolve();

    conn1.triggerReconnecting();

    const p1 = RealtimeService.ensureConnected(jwtUser2);
    const p2 = RealtimeService.ensureConnected(jwtUser2);

    expect(conn1.connection.stop).toHaveBeenCalledTimes(1);
    expect(conn2.connection.start).not.toHaveBeenCalled();

    resolveStop();
    const [r1, r2] = await Promise.all([p1, p2]);

    expect(r1).toBe(true);
    expect(r2).toBe(true);
    expect(conn2.connection.start).toHaveBeenCalledTimes(1);
    expect(conn3.connection.start).not.toHaveBeenCalled();

    unsubNotif();
  });

  it("subscribes to RideCheckInUpdated, delivers live check-in payloads, and disconnects on last unsubscribe", async () => {
    const checkInEvents: unknown[] = [];
    const unsubCheckIn = RealtimeService.subscribeRideCheckInUpdated("jwt-checkin", (e) =>
      checkInEvents.push(e)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    mockHub.handlers.get(HUB_EVENTS.RideCheckInUpdated)?.({
      transportId: "tr-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-1",
      participantRole: "Driver",
      actorUserId: "user-drv",
      status: "RunningLate",
      delayMinutes: 15,
      updatedAtUtc: "2026-12-13T16:00:00Z",
    });

    expect(checkInEvents).toHaveLength(1);
    expect(checkInEvents[0]).toMatchObject({
      transportId: "tr-1",
      participantRole: "Driver",
      status: "RunningLate",
      delayMinutes: 15,
    });

    unsubCheckIn();
    await vi.waitFor(() => {
      expect(mockHub.connection.stop).toHaveBeenCalledTimes(1);
    });
  });

  it("subscribes to RideLocationUpdated, delivers live location payloads, and disconnects on last unsubscribe", async () => {
    const locationEvents: unknown[] = [];
    const unsubLocation = RealtimeService.subscribeRideLocationUpdated("jwt-loc", (e) =>
      locationEvents.push(e)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    mockHub.handlers.get(HUB_EVENTS.RideLocationUpdated)?.({
      transportOfferId: "offer-live-1",
      isActive: true,
      latitude: 59.437,
      longitude: 24.7536,
      heading: 180,
      updatedAtUtc: "2026-12-15T12:00:00Z",
      expiresAtUtc: "2026-12-15T12:15:00Z",
    });

    expect(locationEvents).toHaveLength(1);
    expect(locationEvents[0]).toMatchObject({
      transportOfferId: "offer-live-1",
      isActive: true,
      latitude: 59.437,
      longitude: 24.7536,
      heading: 180,
    });

    unsubLocation();
    await vi.waitFor(() => {
      expect(mockHub.connection.stop).toHaveBeenCalledTimes(1);
    });
  });

  it("refreshes an expired JWT via single-flight handler during scheduleRetry and rejoins rides", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtInitial = makeJwtWithExp("u-1", 10, "initial");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const refreshHandler = vi.fn().mockResolvedValue({ status: "refreshed", token: jwtFresh });
    const unauthorizedHandler = vi.fn();

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    RealtimeService.setUnauthorizedHandler(unauthorizedHandler);

    const onReconnected = vi.fn();
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(jwtInitial, "tr-exp-retry", () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-exp-retry");
    });

    mockHub.connection.invoke.mockClear();
    onReconnected.mockClear();
    mockHub.triggerClose();

    // Advance past JWT expiry (10s) and trigger the 15s scheduleRetry timer
    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-exp-retry");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });

    const urlOptions = mockHub.withUrl.mock.calls[mockHub.withUrl.mock.calls.length - 1]?.[1] as
      { accessTokenFactory?: () => string | Promise<string> } | undefined;
    expect(urlOptions?.accessTokenFactory?.()).toBe(jwtFresh);
    expect(unauthorizedHandler).not.toHaveBeenCalled();

    unsubRide();
    unsubReconnected();
  });

  it("refreshes once after a negotiate 401 failure and recovers connection", async () => {
    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtStale = makeJwtWithExp("u-1", 300, "skewed");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const refreshHandler = vi.fn().mockResolvedValue({ status: "refreshed", token: jwtFresh });
    const unauthorizedHandler = vi.fn();

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    RealtimeService.setUnauthorizedHandler(unauthorizedHandler);

    mockHub.connection.start.mockRejectedValueOnce(new HttpError("Unauthorized", 401));

    const joinStates: boolean[] = [];
    const unsubRide = RealtimeService.subscribeRideChat(
      jwtStale,
      "tr-401-recover",
      () => {},
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-401-recover");
    });

    expect(RealtimeService.getStatus()).toBe("connected");
    expect(joinStates[joinStates.length - 1]).toBe(true);
    expect(unauthorizedHandler).not.toHaveBeenCalled();

    unsubRide();
  });

  it("stops retrying and calls unauthorized handler when refresh returns terminal rejection", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp }))}.sig`;
    };

    const jwtInitial = makeJwtWithExp("u-1", 5);
    const refreshHandler = vi.fn().mockResolvedValue({ status: "rejected" });
    const unauthorizedHandler = vi.fn();

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    RealtimeService.setUnauthorizedHandler(unauthorizedHandler);

    const unsubNotif = RealtimeService.subscribeNotifications(jwtInitial, () => {});
    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    mockHub.triggerClose();
    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(unauthorizedHandler).toHaveBeenCalledTimes(1);
    });

    expect(RealtimeService.getStatus()).toBe("disconnected");
    expect(mockHub.connection.start).toHaveBeenCalledTimes(1);

    // Advance further to confirm no additional retry timers are scheduled after terminal rejection
    await vi.advanceTimersByTimeAsync(60_000);
    expect(refreshHandler).toHaveBeenCalledTimes(1);
    expect(mockHub.connection.start).toHaveBeenCalledTimes(1);

    unsubNotif();
  });

  it("preserves retry across transient refresh errors and recovers once refresh succeeds", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtExpired = makeJwtWithExp("u-1", -10, "expired");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const refreshHandler = vi
      .fn()
      .mockResolvedValueOnce({ status: "transient_error" })
      .mockResolvedValueOnce({ status: "refreshed", token: jwtFresh });
    const unauthorizedHandler = vi.fn();

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    RealtimeService.setUnauthorizedHandler(unauthorizedHandler);

    const unsubNotif = RealtimeService.subscribeNotifications(jwtExpired, () => {});

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(RealtimeService.getStatus()).toBe("disconnected");
    });
    expect(unauthorizedHandler).not.toHaveBeenCalled();
    expect(mockHub.connection.start).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });
    expect(RealtimeService.getStatus()).toBe("connected");
    expect(unauthorizedHandler).not.toHaveBeenCalled();

    unsubNotif();
  });

  it("discards in-flight refresh results if session clears or switches user before refresh resolves", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const user1ExpiredJwt = makeJwtWithExp("u-1", -10, "u1-exp");
    const user1FreshJwt = makeJwtWithExp("u-1", 900, "u1-fresh");
    const user2ValidJwt = makeJwtWithExp("u-2", 900, "u2-valid");

    let resolveFirstRefresh!: (value: { status: "refreshed"; token: string }) => void;
    const refreshHandler = vi.fn().mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveFirstRefresh = resolve;
        })
    );
    const unauthorizedHandler = vi.fn();

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    RealtimeService.setUnauthorizedHandler(unauthorizedHandler);

    const unsubNotif = RealtimeService.subscribeNotifications(user1ExpiredJwt, () => {});
    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
    });

    // Logout clears session while refresh is in flight
    await RealtimeService.ensureConnected("");
    resolveFirstRefresh({ status: "refreshed", token: user1FreshJwt });
    await vi.advanceTimersByTimeAsync(0);

    expect(mockHub.connection.start).not.toHaveBeenCalled();
    expect(unauthorizedHandler).not.toHaveBeenCalled();

    // User 1 refresh in flight when User 2 logs in: old rejection must not kill User 2 session
    let resolveSecondRefresh!: (value: { status: "rejected" }) => void;
    refreshHandler.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveSecondRefresh = resolve;
        })
    );

    void RealtimeService.ensureConnected(user1ExpiredJwt);
    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(2);
    });

    const user2Connected = await RealtimeService.ensureConnected(user2ValidJwt);
    expect(user2Connected).toBe(true);
    expect(mockHub.connection.start).toHaveBeenCalledTimes(1);

    resolveSecondRefresh({ status: "rejected" });
    await vi.advanceTimersByTimeAsync(0);

    expect(RealtimeService.getStatus()).toBe("connected");
    expect(unauthorizedHandler).not.toHaveBeenCalled();
    const urlOptions = mockHub.withUrl.mock.calls[mockHub.withUrl.mock.calls.length - 1]?.[1] as
      { accessTokenFactory?: () => string | Promise<string> } | undefined;
    expect(urlOptions?.accessTokenFactory?.()).toBe(user2ValidJwt);

    unsubNotif();
  });

  it("coalesces accessTokenFactory refreshes through single-flight handler when JWT is expired", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtInitial = makeJwtWithExp("u-1", 5, "initial");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    let resolveRefresh!: (value: { status: "refreshed"; token: string }) => void;
    const refreshHandler = vi.fn(
      () =>
        new Promise<{ status: "refreshed"; token: string }>((resolve) => {
          resolveRefresh = resolve;
        })
    );

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    const unsubNotif = RealtimeService.subscribeNotifications(jwtInitial, () => {});

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    const urlOptions = mockHub.withUrl.mock.calls[mockHub.withUrl.mock.calls.length - 1]?.[1] as
      { accessTokenFactory?: () => string | Promise<string> } | undefined;

    await vi.advanceTimersByTimeAsync(10_000);

    const tokenPromise1 = Promise.resolve(urlOptions?.accessTokenFactory?.());
    const tokenPromise2 = Promise.resolve(urlOptions?.accessTokenFactory?.());
    expect(refreshHandler).toHaveBeenCalledTimes(1);

    resolveRefresh({ status: "refreshed", token: jwtFresh });
    await expect(Promise.all([tokenPromise1, tokenPromise2])).resolves.toEqual([
      jwtFresh,
      jwtFresh,
    ]);
    expect(urlOptions?.accessTokenFactory?.()).toBe(jwtFresh);

    unsubNotif();
  });

  it("preserves an active Reconnecting connection when token refresh propagates ensureConnected for the same user", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtInitial = makeJwtWithExp("u-1", 5, "initial");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const onReconnected = vi.fn();
    const joinStates: boolean[] = [];

    // Simulate App.tsx handleTokenRefresh updating React state and triggering ensureConnected(jwtFresh)
    const refreshHandler = vi.fn(async () => {
      void RealtimeService.ensureConnected(jwtFresh);
      return { status: "refreshed" as const, token: jwtFresh };
    });

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(
      jwtInitial,
      "tr-reconnecting",
      () => {},
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-reconnecting");
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);

    const urlOptions = mockHub.withUrl.mock.calls[mockHub.withUrl.mock.calls.length - 1]?.[1] as
      { accessTokenFactory?: () => string | Promise<string> } | undefined;

    mockHub.connection.invoke.mockClear();
    onReconnected.mockClear();

    // Advance past JWT expiry and enter SignalR automatic Reconnecting state
    await vi.advanceTimersByTimeAsync(10_000);
    mockHub.triggerReconnecting();
    expect(RealtimeService.getStatus()).toBe("reconnecting");
    expect(joinStates[joinStates.length - 1]).toBe(false);

    // SignalR calls accessTokenFactory during reconnect -> triggers refresh -> ensureConnected(jwtFresh)
    const refreshedToken = await urlOptions?.accessTokenFactory?.();
    expect(refreshedToken).toBe(jwtFresh);
    expect(mockHub.connection.stop).not.toHaveBeenCalled();
    expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    expect(RealtimeService.getStatus()).toBe("reconnecting");

    // SignalR completes automatic reconnect -> must rejoin active rides and notify onReconnected
    mockHub.triggerReconnected();
    await vi.waitFor(() => {
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-reconnecting");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);
    expect(RealtimeService.getStatus()).toBe("connected");

    unsubRide();
    unsubReconnected();
  });

  it("preserves in-flight executeRetry when token refresh propagates ensureConnected for the same user and still runs JoinRide and onReconnected", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtInitial = makeJwtWithExp("u-1", 5, "initial");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const onReconnected = vi.fn();
    const joinStates: boolean[] = [];

    // Simulate App.tsx handleTokenRefresh calling setAuth(nextAuth) which invokes ensureConnected(jwtFresh)
    const refreshHandler = vi.fn(async () => {
      void RealtimeService.ensureConnected(jwtFresh);
      return { status: "refreshed" as const, token: jwtFresh };
    });

    RealtimeService.setTokenRefreshHandler(refreshHandler);
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(
      jwtInitial,
      "tr-retry-refresh",
      () => {},
      (joined) => joinStates.push(joined)
    );

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-retry-refresh");
    });

    mockHub.connection.invoke.mockClear();
    onReconnected.mockClear();
    mockHub.triggerClose();

    await vi.advanceTimersByTimeAsync(15_000);

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-retry-refresh");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });
    expect(joinStates[joinStates.length - 1]).toBe(true);
    expect(RealtimeService.getStatus()).toBe("connected");

    unsubRide();
    unsubReconnected();
  });

  it("recovers cleanly when connectWithGeneration or executeRetry receives an aborted refresh", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtExpired = makeJwtWithExp("u-1", -10, "expired");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");

    // 1st attempt (connectWithGeneration): aborted without a new token -> schedules retry
    // 2nd attempt (executeRetry): aborted without a new token -> schedules another retry
    // 3rd attempt (executeRetry): refreshed -> connects and notifies onReconnected
    const refreshHandler = vi
      .fn()
      .mockResolvedValueOnce({ status: "aborted" })
      .mockResolvedValueOnce({ status: "aborted" })
      .mockResolvedValueOnce({ status: "refreshed", token: jwtFresh });

    const onReconnected = vi.fn();
    RealtimeService.setTokenRefreshHandler(refreshHandler);
    const unsubReconnected = RealtimeService.onReconnected(onReconnected);
    const unsubRide = RealtimeService.subscribeRideChat(jwtExpired, "tr-aborted-retry", () => {});

    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(RealtimeService.getStatus()).toBe("disconnected");
    });

    await vi.advanceTimersByTimeAsync(15_000);
    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(2);
      expect(RealtimeService.getStatus()).toBe("disconnected");
    });

    await vi.advanceTimersByTimeAsync(15_000);
    await vi.waitFor(() => {
      expect(refreshHandler).toHaveBeenCalledTimes(3);
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
      expect(mockHub.connection.invoke).toHaveBeenCalledWith("JoinRide", "tr-aborted-retry");
      expect(onReconnected).toHaveBeenCalledTimes(1);
    });
    expect(RealtimeService.getStatus()).toBe("connected");

    unsubRide();
    unsubReconnected();
  });

  it("retries immediately in startConnection when 401 occurs after ensureConnected updated currentJwt during startup", async () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T08:00:00Z"));

    const makeJwtWithExp = (userId: string, expOffsetSec: number, jti: string) => {
      const exp = Math.floor(Date.now() / 1000) + expOffsetSec;
      return `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp, jti }))}.sig`;
    };

    const jwtOld = makeJwtWithExp("u-1", 300, "old");
    const jwtFresh = makeJwtWithExp("u-1", 900, "fresh");
    const refreshHandler = vi.fn().mockResolvedValue({ status: "aborted" });
    RealtimeService.setTokenRefreshHandler(refreshHandler);

    let rejectFirstStart!: (err: unknown) => void;
    mockHub.connection.start
      .mockImplementationOnce(
        () =>
          new Promise<void>((_resolve, reject) => {
            rejectFirstStart = reject;
          })
      )
      .mockImplementationOnce(async () => {
        mockHub.connection.state = HubConnectionState.Connected;
      });

    const unsubNotif = RealtimeService.subscribeNotifications(jwtOld, () => {});
    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(1);
    });

    // While connection.start() is in flight with jwtOld, ensureConnected updates currentJwt to jwtFresh
    void RealtimeService.ensureConnected(jwtFresh);

    // First connection.start() rejects with 401 -> must detect startedWithJwt !== jwtFresh and retry immediately
    rejectFirstStart(new HttpError("Unauthorized", 401));

    await vi.waitFor(() => {
      expect(mockHub.connection.start).toHaveBeenCalledTimes(2);
      expect(RealtimeService.getStatus()).toBe("connected");
    });
    expect(refreshHandler).not.toHaveBeenCalled();

    unsubNotif();
  });
});
