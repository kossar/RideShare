import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type {
  ChatMessageModel,
  ConversationSummaryModel,
  NotificationModel,
} from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import type {
  MatchStatusChangedEvent,
  RealtimeConnectionStatus,
} from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";
import MessagesIndex from "./MessagesIndex";

function makeJwt(sub: string, jti = "1"): string {
  const encode = (obj: object) => btoa(JSON.stringify(obj));
  return `${encode({ alg: "HS256", typ: "JWT" })}.${encode({ sub, jti })}.sig`;
}

const mockRealtime = vi.hoisted(() => {
  const statusListeners = new Set<(s: RealtimeConnectionStatus) => void>();
  const reconnectListeners = new Set<() => void>();
  const notifListeners = new Set<(n: NotificationModel) => void>();
  const matchListeners = new Set<(e: MatchStatusChangedEvent) => void>();
  const chatListeners = new Set<(m: ChatMessageModel) => void>();

  return {
    emitNotification: (n: NotificationModel) => {
      for (const l of notifListeners) l(n);
    },
    emitReconnected: () => {
      for (const l of reconnectListeners) l();
    },
    reset: () => {
      statusListeners.clear();
      reconnectListeners.clear();
      notifListeners.clear();
      matchListeners.clear();
      chatListeners.clear();
    },
    service: {
      getStatus: () => "connected" as const,
      onStatusChange: vi.fn((cb: (s: RealtimeConnectionStatus) => void) => {
        statusListeners.add(cb);
        cb("connected");
        return () => statusListeners.delete(cb);
      }),
      onReconnected: vi.fn((cb: () => void) => {
        reconnectListeners.add(cb);
        return () => reconnectListeners.delete(cb);
      }),
      subscribeNotifications: vi.fn((_jwt: string, cb: (n: NotificationModel) => void) => {
        notifListeners.add(cb);
        return () => notifListeners.delete(cb);
      }),
      subscribeMatchStatusChanged: vi.fn(
        (_jwt: string, cb: (e: MatchStatusChangedEvent) => void) => {
          matchListeners.add(cb);
          return () => matchListeners.delete(cb);
        }
      ),
      subscribeRideChat: vi.fn(
        (
          _jwt: string,
          _transportId: string,
          cb: (m: ChatMessageModel) => void,
          onJoin?: (joined: boolean) => void
        ) => {
          chatListeners.add(cb);
          onJoin?.(true);
          return () => chatListeners.delete(cb);
        }
      ),
    },
  };
});

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: mockRealtime.service,
}));

const sampleConv1: ConversationSummaryModel = {
  transportId: "tr-1",
  targetAdId: "offer-1",
  targetAdType: "Offer",
  role: "Passenger",
  matchStatus: "Accepted",
  originCity: "Tallinn",
  destinationCity: "Tartu",
  startAt: "2027-06-01T09:00:00Z",
  counterpartUserId: "driver-1",
  counterpartName: "Kalle Kivi",
  lastMessagePreview: "Kohtume Balti jaamas",
  lastMessageAt: "2026-12-10T10:00:00Z",
  lastMessageSenderId: "driver-1",
  lastActivityAt: "2026-12-10T10:00:00Z",
  unreadCount: 2,
  isReadOnly: false,
  isBlocked: false,
  matchCreatedAt: "2026-12-10T08:00:00Z",
};

const sampleConv2: ConversationSummaryModel = {
  transportId: "tr-2",
  targetAdId: "need-2",
  targetAdType: "Need",
  role: "Driver",
  matchStatus: "Submitted",
  originCity: "Pärnu",
  destinationCity: "Tallinn",
  startAt: "2027-06-02T14:00:00Z",
  counterpartUserId: "passenger-2",
  counterpartName: "Mari Mets",
  lastMessagePreview: null,
  lastMessageAt: null,
  lastMessageSenderId: null,
  lastActivityAt: "2026-12-09T12:00:00Z",
  unreadCount: 0,
  isReadOnly: false,
  isBlocked: false,
  matchCreatedAt: "2026-12-09T12:00:00Z",
};

function renderInbox(initialEntry = "/messages", userId = "me-1") {
  const token = makeJwt(userId);
  return render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <AppContextProvider
        value={{
          auth: { token, firstname: "Minu", lastname: "Nimi" },
          setState: vi.fn(),
        }}
      >
        <Routes>
          <Route path="/messages" element={<MessagesIndex />} />
          <Route path="/transportoffers/:id" element={<div>Offer Detail Route</div>} />
        </Routes>
      </AppContextProvider>
    </MemoryRouter>
  );
}

describe("MessagesIndex", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    mockRealtime.reset();
    vi.spyOn(TransportService, "markMessagesRead").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 2 },
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders empty state when user has no conversations", async () => {
    vi.spyOn(TransportService, "getConversations").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 20,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
        totalUnreadCount: 0,
      },
    });

    renderInbox();

    expect(await screen.findByText(/Sul ei ole veel ühtegi sõiduvestlust/i)).toBeInTheDocument();
  });

  it("renders error state with retry and recovers on retry", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Serveri viga"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv1],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
          hasMore: false,
          totalUnreadCount: 2,
        },
      });
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    renderInbox();

    expect(await screen.findByText("Serveri viga")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();
  });

  it("deep-links to ?transportId=, marks messages read, sends reply, and refreshes on SignalR", async () => {
    const user = userEvent.setup();
    const getConvsSpy = vi.spyOn(TransportService, "getConversations").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [sampleConv1, sampleConv2],
        page: 1,
        pageSize: 20,
        totalCount: 2,
        totalPages: 1,
        hasMore: false,
        totalUnreadCount: 2,
      },
    });
    const getMsgsSpy = vi
      .spyOn(TransportService, "getMessages")
      .mockImplementation(async (transportId) => ({
        ok: true,
        statusCode: 200,
        data: {
          items:
            transportId === "tr-1"
              ? [
                  {
                    id: "m-1",
                    transportId: "tr-1",
                    senderId: "driver-1",
                    senderName: "Kalle Kivi",
                    content: "Kohtume Balti jaamas",
                    createdAt: "2026-12-10T10:00:00Z",
                    readAt: null,
                    isOwnMessage: false,
                  },
                ]
              : [],
          hasMore: false,
        },
      }));
    vi.spyOn(TransportService, "sendMessage").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "m-2",
        transportId: "tr-2",
        senderId: "me-1",
        senderName: "Minu Nimi",
        content: "Olen kell 14 kohal",
        createdAt: "2026-12-10T11:00:00Z",
        readAt: null,
        isOwnMessage: true,
      },
    });

    renderInbox("/messages?transportId=tr-1");

    expect(await screen.findByText("Vestlus: Kalle Kivi")).toBeInTheDocument();
    await waitFor(() => {
      expect(getMsgsSpy).toHaveBeenCalledWith("tr-1", expect.any(String));
      expect(TransportService.markMessagesRead).toHaveBeenCalledWith("tr-1", expect.any(String));
    });

    // Unread chip disappears once tr-1 unread messages are marked read
    await waitFor(() => {
      expect(screen.queryByText("2 lugemata")).not.toBeInTheDocument();
    });

    // Switch to tr-2 and send a reply
    await user.click(screen.getByText("Mari Mets"));
    expect(await screen.findByText("Vestlus: Mari Mets")).toBeInTheDocument();

    await user.type(screen.getByPlaceholderText(/Kirjuta sõnum/i), "Olen kell 14 kohal");
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));

    expect(await screen.findByText(/Sina: Olen kell 14 kohal/i)).toBeInTheDocument();

    // SignalR ChatMessageReceived triggers silent conversations refresh
    const callsBefore = getConvsSpy.mock.calls.length;
    act(() => {
      mockRealtime.emitNotification({
        id: "n-chat-live",
        type: "ChatMessageReceived",
        title: "Uus sõnum",
        body: "Tere",
        linkUrl: "/transportoffers/offer-1?openChat=tr-1",
        relatedTransportId: "tr-1",
        isRead: false,
        readAt: null,
        createdAt: "2026-12-10T11:05:00Z",
      });
    });

    await waitFor(() => {
      expect(getConvsSpy.mock.calls.length).toBeGreaterThan(callsBefore);
    });
  });

  it("loads additional pages when Load more is clicked", async () => {
    const user = userEvent.setup();
    const getConvsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv1],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: true,
          totalUnreadCount: 2,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv2],
          page: 2,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: false,
          totalUnreadCount: 2,
        },
      });
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    renderInbox();

    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();
    const loadMoreBtn = screen.getByRole("button", { name: /Laadi veel/i });
    await user.click(loadMoreBtn);

    expect(await screen.findByText("Mari Mets")).toBeInTheDocument();
    expect(getConvsSpy).toHaveBeenCalledWith(expect.any(String), 2, 20, expect.any(AbortSignal));
  });

  it("clears loading skeletons when a silent ChatMessageReceived refresh aborts an in-flight initial load", async () => {
    let firstAborted = false;
    let callCount = 0;

    vi.spyOn(TransportService, "getConversations").mockImplementation(
      (_token, _page, _pageSize, signal) => {
        callCount += 1;
        if (callCount === 1) {
          return new Promise((resolve) => {
            signal?.addEventListener(
              "abort",
              () => {
                firstAborted = true;
                resolve({ ok: false, statusCode: 0, aborted: true });
              },
              { once: true }
            );
          });
        }
        return Promise.resolve({
          ok: true,
          statusCode: 200,
          data: {
            items: [sampleConv1],
            page: 1,
            pageSize: 20,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
            totalUnreadCount: 2,
          },
        });
      }
    );
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const { container } = renderInbox();

    // Initial load is in flight: skeletons are shown and refresh button is disabled
    expect(container.querySelectorAll(".MuiSkeleton-root").length).toBeGreaterThan(0);
    const refreshButton = screen.getByRole("button", { name: /Värskenda/i });
    expect(refreshButton).toBeDisabled();

    // SignalR notification fires while initial load is still pending
    act(() => {
      mockRealtime.emitNotification({
        id: "n-chat-race",
        type: "ChatMessageReceived",
        title: "Uus sõnum",
        body: "Tere",
        linkUrl: "/transportoffers/offer-1?openChat=tr-1",
        relatedTransportId: "tr-1",
        isRead: false,
        readAt: null,
        createdAt: "2026-12-10T11:05:00Z",
      });
    });

    expect(firstAborted).toBe(true);
    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();
    await waitFor(() => {
      expect(container.querySelectorAll(".MuiSkeleton-root")).toHaveLength(0);
      expect(refreshButton).toBeEnabled();
    });
  });

  it("clears loading skeletons and shows error state when an onReconnected silent refresh supersedes initial load and fails", async () => {
    let firstAborted = false;
    let callCount = 0;

    vi.spyOn(TransportService, "getConversations").mockImplementation(
      (_token, _page, _pageSize, signal) => {
        callCount += 1;
        if (callCount === 1) {
          return new Promise((resolve) => {
            signal?.addEventListener(
              "abort",
              () => {
                firstAborted = true;
                resolve({ ok: false, statusCode: 0, aborted: true });
              },
              { once: true }
            );
          });
        }
        return Promise.resolve({
          ok: false,
          statusCode: 500,
          messages: ["Ühenduse viga"],
        });
      }
    );

    const { container } = renderInbox();

    expect(container.querySelectorAll(".MuiSkeleton-root").length).toBeGreaterThan(0);
    const refreshButton = screen.getByRole("button", { name: /Värskenda/i });
    expect(refreshButton).toBeDisabled();

    act(() => {
      mockRealtime.emitReconnected();
    });

    expect(firstAborted).toBe(true);
    expect(await screen.findByText("Ühenduse viga")).toBeInTheDocument();
    await waitFor(() => {
      expect(container.querySelectorAll(".MuiSkeleton-root")).toHaveLength(0);
      expect(refreshButton).toBeEnabled();
    });
  });

  it("preserves RideChatPanel draft and loaded conversation pages across silent auth.token rotation for the same user", async () => {
    const user = userEvent.setup();
    const tokenV1 = makeJwt("me-1", "v1");
    const tokenV2 = makeJwt("me-1", "v2");

    const getConvsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv1],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: true,
          totalUnreadCount: 2,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv2],
          page: 2,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: false,
          totalUnreadCount: 2,
        },
      });
    const getMsgsSpy = vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "m-1",
            transportId: "tr-1",
            senderId: "driver-1",
            senderName: "Kalle Kivi",
            content: "Kohtume Balti jaamas",
            createdAt: "2026-12-10T10:00:00Z",
            readAt: null,
            isOwnMessage: false,
          },
        ],
        hasMore: false,
      },
    });
    const sendMsgSpy = vi.spyOn(TransportService, "sendMessage").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "m-2",
        transportId: "tr-1",
        senderId: "me-1",
        senderName: "Minu Nimi",
        content: "Kohtume 5 min pärast",
        createdAt: "2026-12-10T11:00:00Z",
        readAt: null,
        isOwnMessage: true,
      },
    });

    const renderWithToken = (token: string) => (
      <MemoryRouter initialEntries={["/messages?transportId=tr-1"]}>
        <AppContextProvider
          value={{
            auth: { token, firstname: "Minu", lastname: "Nimi" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/messages" element={<MessagesIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const { rerender, container } = render(renderWithToken(tokenV1));

    expect(await screen.findByText("Vestlus: Kalle Kivi")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));
    expect(await screen.findByText("Mari Mets")).toBeInTheDocument();

    const draftInput = screen.getByPlaceholderText(/Kirjuta sõnum/i);
    await user.type(draftInput, "Kohtume 5 min pärast");
    expect(draftInput).toHaveValue("Kohtume 5 min pärast");

    expect(getConvsSpy).toHaveBeenCalledTimes(2);
    expect(getMsgsSpy).toHaveBeenCalledTimes(1);

    // Simulate silent JWT rotation for the same user
    rerender(renderWithToken(tokenV2));

    expect(container.querySelectorAll(".MuiSkeleton-root")).toHaveLength(0);
    expect(getConvsSpy).toHaveBeenCalledTimes(2);
    expect(getMsgsSpy).toHaveBeenCalledTimes(1);
    expect(screen.getByText("Kalle Kivi")).toBeInTheDocument();
    expect(screen.getByText("Mari Mets")).toBeInTheDocument();
    expect(screen.getByPlaceholderText(/Kirjuta sõnum/i)).toHaveValue("Kohtume 5 min pärast");

    // Sending the preserved draft uses the newly rotated token
    await user.click(screen.getByRole("button", { name: /^Saada$/i }));
    await waitFor(() => {
      expect(sendMsgSpy).toHaveBeenCalledWith("tr-1", { content: "Kohtume 5 min pärast" }, tokenV2);
    });
  });

  it("reloads conversations when auth.token switches to a different user", async () => {
    const tokenUser1 = makeJwt("me-1", "v1");
    const tokenUser2 = makeJwt("me-2", "v1");

    const getConvsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv1],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
          hasMore: false,
          totalUnreadCount: 0,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv2],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
          hasMore: false,
          totalUnreadCount: 0,
        },
      });
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const renderWithToken = (token: string) => (
      <MemoryRouter initialEntries={["/messages"]}>
        <AppContextProvider
          value={{
            auth: { token, firstname: "Minu", lastname: "Nimi" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/messages" element={<MessagesIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const { rerender } = render(renderWithToken(tokenUser1));
    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();

    rerender(renderWithToken(tokenUser2));
    expect(await screen.findByText("Mari Mets")).toBeInTheDocument();
    expect(getConvsSpy).toHaveBeenCalledWith(tokenUser2, 1, 20, expect.any(AbortSignal));
  });

  it("aborts in-flight Load More and ignores stale page-2 response when a full reload starts", async () => {
    const user = userEvent.setup();
    let resolvePage2!: (
      value: Awaited<ReturnType<typeof TransportService.getConversations>>
    ) => void;
    let page2Signal: AbortSignal | undefined;
    let callCount = 0;

    const refreshedConv: ConversationSummaryModel = {
      ...sampleConv1,
      transportId: "tr-fresh",
      counterpartName: "Jaan Tamm",
      unreadCount: 5,
    };

    const getConvsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockImplementation((_token, reqPage, _pageSize, signal) => {
        callCount += 1;
        if (callCount === 1) {
          return Promise.resolve({
            ok: true,
            statusCode: 200,
            data: {
              items: [sampleConv1],
              page: 1,
              pageSize: 20,
              totalCount: 2,
              totalPages: 2,
              hasMore: true,
              totalUnreadCount: 2,
            },
          });
        }
        if (callCount === 2) {
          expect(reqPage).toBe(2);
          page2Signal = signal;
          return new Promise((resolve) => {
            resolvePage2 = resolve;
          });
        }
        if (callCount === 3) {
          expect(reqPage).toBe(1);
          return Promise.resolve({
            ok: true,
            statusCode: 200,
            data: {
              items: [refreshedConv],
              page: 1,
              pageSize: 20,
              totalCount: 2,
              totalPages: 2,
              hasMore: true,
              totalUnreadCount: 5,
            },
          });
        }
        return Promise.resolve({
          ok: true,
          statusCode: 200,
          data: {
            items: [sampleConv2],
            page: 2,
            pageSize: 20,
            totalCount: 2,
            totalPages: 2,
            hasMore: false,
            totalUnreadCount: 5,
          },
        });
      });

    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    renderInbox();

    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();

    // Start Load More (page 2 stays in flight)
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));
    await waitFor(() => {
      expect(callCount).toBe(2);
    });
    expect(page2Signal?.aborted).toBe(false);

    // Trigger a full reload while page 2 is still in flight
    act(() => {
      mockRealtime.emitNotification({
        id: "n-refresh-race",
        type: "ChatMessageReceived",
        title: "Uus sõnum",
        body: "Tere",
        linkUrl: "/transportoffers/offer-1?openChat=tr-fresh",
        relatedTransportId: "tr-fresh",
        isRead: false,
        readAt: null,
        createdAt: "2026-12-10T11:05:00Z",
      });
    });

    // In-flight append request must be aborted immediately
    expect(page2Signal?.aborted).toBe(true);
    expect(await screen.findByText("Jaan Tamm")).toBeInTheDocument();
    expect(screen.getByText("5 lugemata")).toBeInTheDocument();

    // Even if the superseded page-2 promise resolves with stale data instead of aborted:true,
    // the stale-response guard must prevent overwriting conversations, page, hasMore, or unread count
    await act(async () => {
      resolvePage2({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv2],
          page: 2,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: false,
          totalUnreadCount: 1,
        },
      });
    });

    expect(screen.queryByText("Mari Mets")).not.toBeInTheDocument();
    expect(screen.getByText("Jaan Tamm")).toBeInTheDocument();
    expect(screen.getByText("5 lugemata")).toBeInTheDocument();

    // Load More button must remain enabled (not stuck in loadingMore) and request page 2 again
    const loadMoreBtn = screen.getByRole("button", { name: /Laadi veel/i });
    expect(loadMoreBtn).toBeEnabled();
    await user.click(loadMoreBtn);

    expect(await screen.findByText("Mari Mets")).toBeInTheDocument();
    expect(getConvsSpy).toHaveBeenLastCalledWith(
      expect.any(String),
      2,
      20,
      expect.any(AbortSignal)
    );
  });

  it("aborts in-flight Load More request on unmount", async () => {
    const user = userEvent.setup();
    let page2Signal: AbortSignal | undefined;
    let callCount = 0;

    vi.spyOn(TransportService, "getConversations").mockImplementation(
      (_token, _reqPage, _pageSize, signal) => {
        callCount += 1;
        if (callCount === 1) {
          return Promise.resolve({
            ok: true,
            statusCode: 200,
            data: {
              items: [sampleConv1],
              page: 1,
              pageSize: 20,
              totalCount: 2,
              totalPages: 2,
              hasMore: true,
              totalUnreadCount: 2,
            },
          });
        }
        page2Signal = signal;
        return new Promise(() => {
          // Intentionally unresolved to simulate in-flight request during unmount
        });
      }
    );
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    const { unmount } = renderInbox();

    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));
    await waitFor(() => {
      expect(page2Signal).toBeDefined();
    });
    expect(page2Signal?.aborted).toBe(false);

    unmount();

    expect(page2Signal?.aborted).toBe(true);
  });

  it("displays an inline error with retry when Load More fails and recovers on retry", async () => {
    const user = userEvent.setup();
    const getConvsSpy = vi
      .spyOn(TransportService, "getConversations")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv1],
          page: 1,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: true,
          totalUnreadCount: 2,
        },
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Lehekülje laadimine ebaõnnestus"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [sampleConv2],
          page: 2,
          pageSize: 20,
          totalCount: 2,
          totalPages: 2,
          hasMore: false,
          totalUnreadCount: 2,
        },
      });
    vi.spyOn(TransportService, "getMessages").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], hasMore: false },
    });

    renderInbox();

    expect(await screen.findByText("Kalle Kivi")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Laadi veel/i }));

    // Inline error appears while keeping existing page-1 conversations visible
    expect(await screen.findByText("Lehekülje laadimine ebaõnnestus")).toBeInTheDocument();
    expect(screen.getByText("Kalle Kivi")).toBeInTheDocument();

    // Retry reloads page 2 and clears the error
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText("Mari Mets")).toBeInTheDocument();
    expect(screen.queryByText("Lehekülje laadimine ebaõnnestus")).not.toBeInTheDocument();
    expect(getConvsSpy).toHaveBeenLastCalledWith(
      expect.any(String),
      2,
      20,
      expect.any(AbortSignal)
    );
  });
});
