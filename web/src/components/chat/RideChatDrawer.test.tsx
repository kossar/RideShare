import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { ChatMessageModel } from "../../api/types";
import { AccountService } from "../../services/AccountService";
import { ModerationService } from "../../services/ModerationService";
import type {
  MatchStatusChangedEvent,
  RealtimeConnectionStatus,
} from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";
import RideChatDrawer, { POLL_INTERVAL_MS } from "./RideChatDrawer";

const mockRealtime = vi.hoisted(() => {
  let status: RealtimeConnectionStatus = "disconnected";
  const statusListeners = new Set<(s: RealtimeConnectionStatus) => void>();
  const reconnectListeners = new Set<() => void>();
  const chatListeners = new Set<(msg: ChatMessageModel) => void>();
  const joinListeners = new Set<(joined: boolean) => void>();
  const matchStatusListeners = new Set<(e: MatchStatusChangedEvent) => void>();

  return {
    setStatus: (next: RealtimeConnectionStatus) => {
      status = next;
      for (const l of statusListeners) l(next);
    },
    setJoined: (joined: boolean) => {
      for (const l of joinListeners) l(joined);
    },
    emitChatMessage: (msg: ChatMessageModel) => {
      for (const l of chatListeners) l(msg);
    },
    emitMatchStatus: (e: MatchStatusChangedEvent) => {
      for (const l of matchStatusListeners) l(e);
    },
    reset: () => {
      status = "disconnected";
      statusListeners.clear();
      reconnectListeners.clear();
      chatListeners.clear();
      joinListeners.clear();
      matchStatusListeners.clear();
    },
    service: {
      getStatus: () => status,
      onStatusChange: vi.fn((cb: (s: RealtimeConnectionStatus) => void) => {
        statusListeners.add(cb);
        cb(status);
        return () => statusListeners.delete(cb);
      }),
      onReconnected: vi.fn((cb: () => void) => {
        reconnectListeners.add(cb);
        return () => reconnectListeners.delete(cb);
      }),
      subscribeRideChat: vi.fn(
        (
          _jwt: string,
          _transportId: string,
          onMsg: (msg: ChatMessageModel) => void,
          onJoin?: (joined: boolean) => void
        ) => {
          chatListeners.add(onMsg);
          if (onJoin) {
            joinListeners.add(onJoin);
            onJoin(status === "connected");
          }
          return () => {
            chatListeners.delete(onMsg);
            if (onJoin) joinListeners.delete(onJoin);
          };
        }
      ),
      subscribeMatchStatusChanged: vi.fn(
        (_jwt: string, cb: (e: MatchStatusChangedEvent) => void) => {
          matchStatusListeners.add(cb);
          return () => matchStatusListeners.delete(cb);
        }
      ),
    },
  };
});

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: mockRealtime.service,
}));

vi.mock("../../services/TransportService", () => ({
  TransportService: {
    getMessages: vi.fn(),
    markMessagesRead: vi.fn(),
    sendMessage: vi.fn(),
  },
}));

describe("RideChatDrawer", () => {
  let setIntervalSpy: { mockRestore: () => void } | null = null;

  const enableFakePollingTimers = (fakeOnlyIntervals = false) => {
    setIntervalSpy?.mockRestore();
    setIntervalSpy = null;
    if (fakeOnlyIntervals) {
      vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
    } else {
      vi.useFakeTimers();
    }
  };

  beforeEach(() => {
    vi.useRealTimers();
    vi.clearAllMocks();
    mockRealtime.reset();
    vi.mocked(TransportService.markMessagesRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 0 },
    });
    const realSetInterval = window.setInterval.bind(window);
    setIntervalSpy = vi.spyOn(window, "setInterval").mockImplementation(((
      handler: TimerHandler,
      timeout?: number,
      ...args: unknown[]
    ) => {
      if (timeout === POLL_INTERVAL_MS) {
        return 0 as unknown as ReturnType<typeof window.setInterval>;
      }
      return realSetInterval(handler, timeout, ...args);
    }) as typeof window.setInterval);
  });

  afterEach(() => {
    vi.useRealTimers();
    setIntervalSpy?.mockRestore();
    setIntervalSpy = null;
  });

  it("loads messages, safely renders HTML as plain text, marks unread incoming read via POST, and sends a reply", async () => {
    const onMessagesRead = vi.fn();
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "msg-1",
            transportId: "tr-1",
            senderId: "u-other",
            senderName: "Kalle Kivi",
            content: "Tere! <script>alert(1)</script>",
            createdAt: "2026-12-06T08:00:00Z",
            readAt: null,
            isOwnMessage: false,
          },
        ],
        hasMore: false,
      },
    });
    vi.mocked(TransportService.markMessagesRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 1 },
    });
    vi.mocked(TransportService.sendMessage).mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "msg-2",
        transportId: "tr-1",
        senderId: "u-me",
        senderName: "Mari Mets",
        content: "Kohtume Viru ees!",
        createdAt: "2026-12-06T08:02:00Z",
        readAt: null,
        isOwnMessage: true,
      },
    });

    const user = userEvent.setup();
    render(
      <RideChatDrawer
        open
        transportId="tr-1"
        counterpartName="Kalle Kivi"
        subtitle="Tallinn → Tartu"
        jwt="fake-jwt"
        onClose={vi.fn()}
        onMessagesRead={onMessagesRead}
      />
    );

    expect(await screen.findByText("Tere! <script>alert(1)</script>")).toBeInTheDocument();
    expect(document.querySelector("script")).toBeNull();
    await waitFor(() => {
      expect(TransportService.markMessagesRead).toHaveBeenCalledWith("tr-1", "fake-jwt");
      expect(onMessagesRead).toHaveBeenCalledWith("tr-1");
    });

    const input = screen.getByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(input, "Kohtume Viru ees!");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));

    await waitFor(() => {
      expect(TransportService.sendMessage).toHaveBeenCalledWith(
        "tr-1",
        { content: "Kohtume Viru ees!" },
        "fake-jwt"
      );
    });

    expect(await screen.findByText("Kohtume Viru ees!")).toBeInTheDocument();
  });

  it("shows read-only notice and hides composer when match is closed", async () => {
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-closed"
        counterpartName="Kalle Kivi"
        readOnly
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText(/sobivus on suletud/i)).toBeInTheDocument();
    expect(screen.queryByPlaceholderText(/Kirjuta sõnum/i)).not.toBeInTheDocument();
  });

  it("shows load error with retry and send error feedback when requests fail", async () => {
    vi.mocked(TransportService.getMessages)
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Serveri viga"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [], hasMore: false },
      });
    vi.mocked(TransportService.sendMessage).mockResolvedValue({
      ok: false,
      statusCode: 409,
      messages: ["Sõnumit ei saa saata"],
    });

    const user = userEvent.setup();
    render(
      <RideChatDrawer
        open
        transportId="tr-err"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Serveri viga")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText(/Sõnumeid pole veel/i)).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Kirjuta sõnum/i), "Proovisõnum");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));
    expect(await screen.findByText("Sõnumit ei saa saata")).toBeInTheDocument();
  });

  it("allows blocking the chat counterpart and disables messaging", async () => {
    const user = userEvent.setup();
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });
    const blockSpy = vi.spyOn(AccountService, "blockUser").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "blk-1",
        blockedUserId: "u-other",
        firstName: "Kalle",
        lastName: "Kivi",
        createdAt: "2026-12-08T00:00:00Z",
        hasUpcomingAcceptedRide: true,
      },
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-block"
        counterpartUserId="u-other"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    const blockIconBtn = await screen.findByRole("button", { name: /Blokeeri kasutaja/i });
    await user.click(blockIconBtn);

    expect(await screen.findByText(/Kalle Kivi blokeerimine takistab/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Blokeeri$/i }));

    await waitFor(() => {
      expect(blockSpy).toHaveBeenCalledWith("u-other", "fake-jwt");
    });

    expect(await screen.findByText(/See kasutaja on blokeeritud/i)).toBeInTheDocument();
    expect(
      screen.getByText(/sul on selle kasutajaga endiselt kinnitatud tulevane sõit/i)
    ).toBeInTheDocument();
    expect(screen.queryByPlaceholderText(/Kirjuta sõnum/i)).not.toBeInTheDocument();
  });

  it("receives live ChatMessageReceived without polling when connected and enforces read-only on MatchStatusChanged", async () => {
    enableFakePollingTimers();
    mockRealtime.setStatus("connected");
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const payload = window.btoa(
      JSON.stringify({
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier": "u-me",
      })
    );
    const jwt = `hdr.${payload}.sig`;

    render(
      <RideChatDrawer
        open
        transportId="tr-live"
        counterpartName="Kalle Kivi"
        jwt={jwt}
        onClose={vi.fn()}
      />
    );

    await act(async () => {
      await Promise.resolve();
    });
    expect(TransportService.getMessages).toHaveBeenCalledTimes(1);

    // Advance past multiple poll intervals: zero polling requests should occur while live
    await act(async () => {
      vi.advanceTimersByTime(15_000);
      await Promise.resolve();
    });
    expect(TransportService.getMessages).toHaveBeenCalledTimes(1);

    act(() => {
      mockRealtime.emitChatMessage({
        id: "msg-live-1",
        transportId: "tr-live",
        senderId: "u-other",
        senderName: "Kalle Kivi",
        content: "Reaalajas sõnum!",
        createdAt: "2026-12-08T10:05:00Z",
        readAt: null,
        isOwnMessage: false,
      });
    });

    expect(screen.getByText("Reaalajas sõnum!")).toBeInTheDocument();

    act(() => {
      mockRealtime.emitMatchStatus({
        transportId: "tr-live",
        transportNeedId: "need-1",
        transportOfferId: "offer-1",
        status: "Cancelled",
        occurredAtUtc: "2026-12-08T10:06:00Z",
      });
    });

    expect(screen.getByText(/sobivus on suletud/i)).toBeInTheDocument();
    expect(screen.queryByPlaceholderText(/Kirjuta sõnum/i)).not.toBeInTheDocument();
  });

  it("falls back to polling when SignalR connection is unavailable", async () => {
    enableFakePollingTimers();
    mockRealtime.setStatus("disconnected");
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-fallback"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    await act(async () => {
      await Promise.resolve();
    });
    expect(TransportService.getMessages).toHaveBeenCalledTimes(1);

    await act(async () => {
      fireEvent(document, new Event("visibilitychange"));
      vi.advanceTimersByTime(5_100);
      await Promise.resolve();
    });

    expect(TransportService.getMessages).toHaveBeenCalledTimes(2);
  });

  it("skips POST /messages/read when incoming messages are already read, and marks live incoming messages read", async () => {
    const onMessagesRead = vi.fn();
    mockRealtime.setStatus("connected");
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "msg-read",
            transportId: "tr-read",
            senderId: "u-other",
            senderName: "Kalle Kivi",
            content: "Juba loetud",
            createdAt: "2026-12-08T10:00:00Z",
            readAt: "2026-12-08T10:01:00Z",
            isOwnMessage: false,
          },
        ],
        hasMore: false,
      },
    });
    vi.mocked(TransportService.markMessagesRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 1 },
    });

    const payload = window.btoa(
      JSON.stringify({
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier": "u-me",
      })
    );
    const jwt = `hdr.${payload}.sig`;

    render(
      <RideChatDrawer
        open
        transportId="tr-read"
        counterpartName="Kalle Kivi"
        jwt={jwt}
        onClose={vi.fn()}
        onMessagesRead={onMessagesRead}
      />
    );

    expect(await screen.findByText("Juba loetud")).toBeInTheDocument();
    expect(TransportService.markMessagesRead).not.toHaveBeenCalled();
    expect(onMessagesRead).toHaveBeenCalledWith("tr-read");

    onMessagesRead.mockClear();
    act(() => {
      mockRealtime.emitChatMessage({
        id: "msg-live-unread",
        transportId: "tr-read",
        senderId: "u-other",
        senderName: "Kalle Kivi",
        content: "Uus sõnum",
        createdAt: "2026-12-08T10:05:00Z",
        readAt: null,
        isOwnMessage: false,
      });
    });

    await waitFor(() => {
      expect(TransportService.markMessagesRead).toHaveBeenCalledWith("tr-read", jwt);
      expect(onMessagesRead).toHaveBeenCalledWith("tr-read");
    });
  });

  it("does not clear unread state if POST /messages/read fails", async () => {
    const onMessagesRead = vi.fn();
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "msg-unread",
            transportId: "tr-fail-read",
            senderId: "u-other",
            senderName: "Kalle Kivi",
            content: "Lugemata sõnum",
            createdAt: "2026-12-08T10:00:00Z",
            readAt: null,
            isOwnMessage: false,
          },
        ],
        hasMore: false,
      },
    });
    vi.mocked(TransportService.markMessagesRead).mockResolvedValue({
      ok: false,
      statusCode: 500,
      messages: ["Error"],
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-fail-read"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
        onMessagesRead={onMessagesRead}
      />
    );

    expect(await screen.findByText("Lugemata sõnum")).toBeInTheDocument();
    await waitFor(() => {
      expect(TransportService.markMessagesRead).toHaveBeenCalledWith("tr-fail-read", "fake-jwt");
    });
    expect(onMessagesRead).not.toHaveBeenCalled();
  });

  it("preserves open drawer, draft, liveReadOnly, and in-flight submitMessage completion across silent JWT refresh", async () => {
    const user = userEvent.setup();
    const makeJwt = (userId: string, jti: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId, jti }))}.sig`;
    const jwtInitial = makeJwt("u-me", "1");
    const jwtRefreshed = makeJwt("u-me", "2");
    const jwtThird = makeJwt("u-me", "3");

    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    let resolveSend!: (value: Awaited<ReturnType<typeof TransportService.sendMessage>>) => void;
    const pendingSend = new Promise<Awaited<ReturnType<typeof TransportService.sendMessage>>>(
      (resolve) => {
        resolveSend = resolve;
      }
    );
    vi.mocked(TransportService.sendMessage).mockReturnValueOnce(pendingSend);

    const { rerender } = render(
      <RideChatDrawer
        open
        transportId="tr-refresh"
        counterpartName="Kalle Kivi"
        jwt={jwtInitial}
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText(/Sõnumeid pole veel/i)).toBeInTheDocument();

    const input = screen.getByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(input, "Saadetav sõnum");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));

    await waitFor(() => {
      expect(TransportService.sendMessage).toHaveBeenCalledWith(
        "tr-refresh",
        { content: "Saadetav sõnum" },
        jwtInitial
      );
    });

    rerender(
      <RideChatDrawer
        open
        transportId="tr-refresh"
        counterpartName="Kalle Kivi"
        jwt={jwtRefreshed}
        onClose={vi.fn()}
      />
    );

    expect(TransportService.getMessages).toHaveBeenCalledTimes(1);
    expect(mockRealtime.service.subscribeRideChat).toHaveBeenCalledTimes(1);

    await act(async () => {
      resolveSend({
        ok: true,
        statusCode: 201,
        data: {
          id: "msg-inflight",
          transportId: "tr-refresh",
          senderId: "u-me",
          senderName: "Mari Mets",
          content: "Saadetav sõnum",
          createdAt: "2026-12-08T10:10:00Z",
          readAt: null,
          isOwnMessage: true,
        },
      });
      await pendingSend;
    });

    expect(await screen.findByText("Saadetav sõnum")).toBeInTheDocument();
    expect(screen.getByPlaceholderText(/Kirjuta sõnum/i)).toHaveValue("");
    expect(screen.getByPlaceholderText(/Kirjuta sõnum/i)).toBeEnabled();

    act(() => {
      mockRealtime.emitMatchStatus({
        transportId: "tr-refresh",
        transportNeedId: "n-1",
        transportOfferId: "o-1",
        status: "Cancelled",
        occurredAtUtc: "2026-12-08T10:12:00Z",
      });
    });

    expect(await screen.findByText(/sobivus on suletud/i)).toBeInTheDocument();

    rerender(
      <RideChatDrawer
        open
        transportId="tr-refresh"
        counterpartName="Kalle Kivi"
        jwt={jwtThird}
        onClose={vi.fn()}
      />
    );

    expect(screen.getByText(/sobivus on suletud/i)).toBeInTheDocument();
  });

  it("preserves newly sent messages and merges counterpart updates when an in-flight poll resolves after sendMessage", async () => {
    enableFakePollingTimers(true);
    const user = userEvent.setup();
    const initialMsg: ChatMessageModel = {
      id: "msg-1",
      transportId: "tr-race",
      senderId: "u-other",
      senderName: "Kalle Kivi",
      content: "Tere!",
      createdAt: "2026-12-08T10:00:00Z",
      readAt: null,
      isOwnMessage: false,
    };
    const sentMsg: ChatMessageModel = {
      id: "msg-2",
      transportId: "tr-race",
      senderId: "u-me",
      senderName: "Mari Mets",
      content: "Kohtume Viru ees!",
      createdAt: "2026-12-08T10:02:00Z",
      readAt: null,
      isOwnMessage: true,
    };
    const counterpartMsg: ChatMessageModel = {
      id: "msg-3",
      transportId: "tr-race",
      senderId: "u-other",
      senderName: "Kalle Kivi",
      content: "Sobib, olen teel!",
      createdAt: "2026-12-08T10:01:00Z",
      readAt: null,
      isOwnMessage: false,
    };

    let resolvePoll!: (value: Awaited<ReturnType<typeof TransportService.getMessages>>) => void;
    const pendingPoll = new Promise<Awaited<ReturnType<typeof TransportService.getMessages>>>(
      (resolve) => {
        resolvePoll = resolve;
      }
    );

    vi.mocked(TransportService.getMessages)
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [initialMsg], hasMore: false },
      })
      .mockReturnValueOnce(pendingPoll);
    vi.mocked(TransportService.sendMessage).mockResolvedValueOnce({
      ok: true,
      statusCode: 201,
      data: sentMsg,
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-race"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Tere!")).toBeInTheDocument();

    // Trigger the 5s fallback poll (stays in flight while user sends a message)
    await act(async () => {
      vi.advanceTimersByTime(5_100);
      await Promise.resolve();
    });
    expect(TransportService.getMessages).toHaveBeenCalledTimes(2);

    const input = screen.getByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(input, "Kohtume Viru ees!");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));

    expect(await screen.findByText("Kohtume Viru ees!")).toBeInTheDocument();

    // Now the stale in-flight poll completes without sentMsg, but with an earlier counterpart message
    await act(async () => {
      resolvePoll({
        ok: true,
        statusCode: 200,
        data: { items: [initialMsg, counterpartMsg], hasMore: false },
      });
      await pendingPoll;
    });

    expect(screen.getByText("Tere!")).toBeInTheDocument();
    expect(screen.getByText("Sobib, olen teel!")).toBeInTheDocument();
    expect(screen.getByText("Kohtume Viru ees!")).toBeInTheDocument();

    const bodyText = document.body.textContent ?? "";
    expect(bodyText.indexOf("Tere!")).toBeLessThan(bodyText.indexOf("Sobib, olen teel!"));
    expect(bodyText.indexOf("Sobib, olen teel!")).toBeLessThan(
      bodyText.indexOf("Kohtume Viru ees!")
    );
  });

  it("preserves SignalR live messages when an in-flight poll resolves with stale data", async () => {
    enableFakePollingTimers(true);
    const initialMsg: ChatMessageModel = {
      id: "msg-1",
      transportId: "tr-signalr-race",
      senderId: "u-other",
      senderName: "Kalle Kivi",
      content: "Esimene sõnum",
      createdAt: "2026-12-08T10:00:00Z",
      readAt: "2026-12-08T10:00:30Z",
      isOwnMessage: false,
    };
    const liveMsg: ChatMessageModel = {
      id: "msg-live",
      transportId: "tr-signalr-race",
      senderId: "u-other",
      senderName: "Kalle Kivi",
      content: "Reaalajas saabunud sõnum",
      createdAt: "2026-12-08T10:02:00Z",
      readAt: null,
      isOwnMessage: false,
    };

    let resolvePoll!: (value: Awaited<ReturnType<typeof TransportService.getMessages>>) => void;
    const pendingPoll = new Promise<Awaited<ReturnType<typeof TransportService.getMessages>>>(
      (resolve) => {
        resolvePoll = resolve;
      }
    );

    vi.mocked(TransportService.getMessages)
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [initialMsg], hasMore: false },
      })
      .mockReturnValueOnce(pendingPoll);

    render(
      <RideChatDrawer
        open
        transportId="tr-signalr-race"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Esimene sõnum")).toBeInTheDocument();

    await act(async () => {
      vi.advanceTimersByTime(5_100);
      await Promise.resolve();
    });
    expect(TransportService.getMessages).toHaveBeenCalledTimes(2);

    act(() => {
      mockRealtime.emitChatMessage(liveMsg);
    });
    expect(screen.getByText("Reaalajas saabunud sõnum")).toBeInTheDocument();

    await act(async () => {
      resolvePoll({
        ok: true,
        statusCode: 200,
        data: { items: [initialMsg], hasMore: false },
      });
      await pendingPoll;
    });

    expect(screen.getByText("Esimene sõnum")).toBeInTheDocument();
    expect(screen.getByText("Reaalajas saabunud sõnum")).toBeInTheDocument();
  });

  it("clears previous ride messages when transportId changes while drawer remains open", async () => {
    vi.mocked(TransportService.getMessages)
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "msg-tr-1",
              transportId: "tr-1",
              senderId: "u-other",
              senderName: "Kalle Kivi",
              content: "Esimese sõidu sõnum",
              createdAt: "2026-12-08T10:00:00Z",
              readAt: null,
              isOwnMessage: false,
            },
          ],
          hasMore: false,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              id: "msg-tr-2",
              transportId: "tr-2",
              senderId: "u-other-2",
              senderName: "Mati Tamm",
              content: "Teise sõidu sõnum",
              createdAt: "2026-12-08T11:00:00Z",
              readAt: null,
              isOwnMessage: false,
            },
          ],
          hasMore: false,
        },
      });

    const { rerender } = render(
      <RideChatDrawer
        open
        transportId="tr-1"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Esimese sõidu sõnum")).toBeInTheDocument();

    rerender(
      <RideChatDrawer
        open
        transportId="tr-2"
        counterpartName="Mati Tamm"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    expect(await screen.findByText("Teise sõidu sõnum")).toBeInTheDocument();
    expect(screen.queryByText("Esimese sõidu sõnum")).not.toBeInTheDocument();
  });

  it("allows reporting the chat counterpart via ReportDialog", async () => {
    const user = userEvent.setup();
    vi.mocked(TransportService.getMessages).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });
    const reportSpy = vi.spyOn(ModerationService, "createReport").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rep-chat-1",
        reporterId: "u-me",
        reporterName: "Mari",
        targetUserId: "u-other",
        targetUserName: "Kalle Kivi",
        targetReviewIsDeleted: false,
        category: "Harassment",
        reason: "Solvav käitumine vestluses",
        isDisputed: false,
        status: "Open",
        createdAt: "2026-12-11T10:00:00Z",
      },
    });

    render(
      <RideChatDrawer
        open
        transportId="tr-rep"
        counterpartUserId="u-other"
        counterpartName="Kalle Kivi"
        jwt="fake-jwt"
        onClose={vi.fn()}
      />
    );

    const reportIconBtn = await screen.findByRole("button", { name: /Teata kasutajast/i });
    await user.click(reportIconBtn);

    expect(await screen.findByText(/Teata kasutajast Kalle Kivi/i)).toBeInTheDocument();
    await user.click(screen.getByRole("combobox", { name: /Kategooria/i }));
    await user.click(screen.getByRole("option", { name: /^Ahistamine$/i }));
    await user.type(
      screen.getByPlaceholderText(/Selgita probleemi/i),
      "Solvav käitumine vestluses"
    );
    await user.click(screen.getByRole("button", { name: /Saada teade/i }));

    await waitFor(() => {
      expect(reportSpy).toHaveBeenCalledWith(
        {
          targetUserId: "u-other",
          category: "Harassment",
          reason: "Solvav käitumine vestluses",
        },
        "fake-jwt"
      );
    });
    expect(
      await screen.findByText(/Sinu teade on administraatoritele edastatud/i)
    ).toBeInTheDocument();
  });
});
