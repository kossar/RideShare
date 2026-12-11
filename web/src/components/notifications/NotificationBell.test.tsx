import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { NotificationModel } from "../../api/types";
import { NotificationService } from "../../services/NotificationService";
import type { RealtimeConnectionStatus } from "../../services/RealtimeService";
import NotificationBell from "./NotificationBell";

const mockRealtime = vi.hoisted(() => {
  let status: RealtimeConnectionStatus = "disconnected";
  const statusListeners = new Set<(s: RealtimeConnectionStatus) => void>();
  const reconnectListeners = new Set<() => void>();
  const notificationListeners = new Set<(n: NotificationModel) => void>();

  return {
    setStatus: (next: RealtimeConnectionStatus) => {
      status = next;
      for (const l of statusListeners) l(next);
    },
    emitNotification: (n: NotificationModel) => {
      for (const l of notificationListeners) l(n);
    },
    reset: () => {
      status = "disconnected";
      statusListeners.clear();
      reconnectListeners.clear();
      notificationListeners.clear();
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
      subscribeNotifications: vi.fn((_jwt: string, cb: (n: NotificationModel) => void) => {
        notificationListeners.add(cb);
        return () => notificationListeners.delete(cb);
      }),
    },
  };
});

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: mockRealtime.service,
}));

vi.mock("../../services/NotificationService", () => ({
  NotificationService: {
    getAll: vi.fn(),
    markAsRead: vi.fn(),
    markAllAsRead: vi.fn(),
  },
}));

describe("NotificationBell", () => {
  beforeEach(() => {
    vi.useRealTimers();
    vi.clearAllMocks();
    mockRealtime.reset();
  });

  it("displays unread badge, marks single notification read on click, and navigates to link", async () => {
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 2,
        page: 1,
        pageSize: 30,
        totalCount: 2,
        totalPages: 1,
        hasMore: false,
        items: [
          {
            id: "n-1",
            type: "OfferReceived",
            title: "New ride offer received",
            body: "A driver submitted a ride offer.",
            linkUrl: "/transportneeds/need-123",
            relatedTransportId: "tr-1",
            isRead: false,
            readAt: null,
            createdAt: "2026-12-06T09:00:00Z",
          },
          {
            id: "n-2",
            type: "ChatMessageReceived",
            title: "New message from Kalle",
            body: "Kohtume Viru ees",
            linkUrl: "/transportneeds/need-123",
            relatedTransportId: "tr-1",
            isRead: false,
            readAt: null,
            createdAt: "2026-12-06T09:05:00Z",
          },
        ],
      },
    });
    vi.mocked(NotificationService.markAsRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "n-1",
        type: "OfferReceived",
        title: "New ride offer received",
        body: "A driver submitted a ride offer.",
        linkUrl: "/transportneeds/need-123",
        relatedTransportId: "tr-1",
        isRead: true,
        readAt: "2026-12-06T09:01:00Z",
        createdAt: "2026-12-06T09:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={["/"]}>
        <NotificationBell jwt="fake-jwt" />
        <Routes>
          <Route path="/" element={<div>Home</div>} />
          <Route path="/transportneeds/need-123" element={<div>Need Detail Target</div>} />
        </Routes>
      </MemoryRouter>
    );

    const bellButton = await screen.findByRole("button", { name: /Teavitused \(2 lugemata\)/i });
    await user.click(bellButton);

    const firstItem = await screen.findByText("New ride offer received");
    await user.click(firstItem);

    await waitFor(() => {
      expect(NotificationService.markAsRead).toHaveBeenCalledWith("n-1", "fake-jwt");
    });
    expect(await screen.findByText("Need Detail Target")).toBeInTheDocument();
  });

  it("marks all notifications as read when clicking mark-all-read", async () => {
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 1,
        page: 1,
        pageSize: 30,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
        items: [
          {
            id: "n-1",
            type: "MatchAccepted",
            title: "Ride match accepted",
            body: "Your request was accepted.",
            linkUrl: "/transportoffers/offer-1",
            isRead: false,
            readAt: null,
            createdAt: "2026-12-06T09:00:00Z",
          },
        ],
      },
    });
    vi.mocked(NotificationService.markAllAsRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { markedCount: 1 },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <NotificationBell jwt="fake-jwt" />
      </MemoryRouter>
    );

    const bellButton = await screen.findByRole("button", { name: /Teavitused \(1 lugemata\)/i });
    await user.click(bellButton);

    await user.click(await screen.findByRole("button", { name: /Märgi kõik loetuks/i }));

    await waitFor(() => {
      expect(NotificationService.markAllAsRead).toHaveBeenCalledWith("fake-jwt");
    });
    expect(screen.queryByRole("button", { name: /Märgi kõik loetuks/i })).not.toBeInTheDocument();
  });

  it("shows error state with retry when loading notifications fails", async () => {
    vi.mocked(NotificationService.getAll)
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Load failed"],
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Load failed"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          unreadCount: 0,
          page: 1,
          pageSize: 30,
          totalCount: 0,
          totalPages: 0,
          hasMore: false,
          items: [],
        },
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <NotificationBell jwt="fake-jwt" />
      </MemoryRouter>
    );

    const bellButton = await screen.findByRole("button", { name: /^Teavitused$/i });
    await user.click(bellButton);

    expect(await screen.findByText("Load failed")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));
    expect(await screen.findByText(/Sul ei ole veel ühtegi teavitust/i)).toBeInTheDocument();
  });

  it("highlights ReviewReminder notifications and deep-links straight to the schedule review dialog", async () => {
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 1,
        page: 1,
        pageSize: 30,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
        items: [
          {
            id: "n-review-1",
            type: "ReviewReminder",
            title: "Rate your ride: Tallinn → Tartu",
            body: "Your ride is complete. Leave a rating and review.",
            linkUrl: null,
            relatedTransportId: "tr-done-42",
            isRead: false,
            readAt: null,
            createdAt: "2026-12-07T18:00:00Z",
          },
        ],
      },
    });
    vi.mocked(NotificationService.markAsRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "n-review-1",
        type: "ReviewReminder",
        title: "Rate your ride: Tallinn → Tartu",
        body: "Your ride is complete. Leave a rating and review.",
        linkUrl: null,
        relatedTransportId: "tr-done-42",
        isRead: true,
        readAt: "2026-12-07T18:01:00Z",
        createdAt: "2026-12-07T18:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={["/"]}>
        <NotificationBell jwt="fake-jwt" />
        <Routes>
          <Route path="/" element={<div>Home</div>} />
          <Route path="/my-schedule" element={<div>Schedule Review Target</div>} />
        </Routes>
      </MemoryRouter>
    );

    const bellButton = await screen.findByRole("button", { name: /Teavitused \(1 lugemata\)/i });
    await user.click(bellButton);

    expect(await screen.findByText(/1 sõit ootab hinnangut/i)).toBeInTheDocument();
    expect(screen.getByText("Rate your ride: Tallinn → Tartu")).toBeInTheDocument();

    const rateButtons = screen.getAllByRole("button", { name: /Hinda sõitu/i });
    await user.click(rateButtons[0]);

    await waitFor(() => {
      expect(NotificationService.markAsRead).toHaveBeenCalledWith("n-review-1", "fake-jwt");
    });
    expect(await screen.findByText("Schedule Review Target")).toBeInTheDocument();
  });

  it("updates badge in real time on NotificationCreated without polling when connected", async () => {
    vi.useFakeTimers();
    mockRealtime.setStatus("connected");
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 0,
        page: 1,
        pageSize: 30,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
        items: [],
      },
    });

    render(
      <MemoryRouter>
        <NotificationBell jwt="fake-jwt" />
      </MemoryRouter>
    );

    await act(async () => {
      await Promise.resolve();
    });
    expect(NotificationService.getAll).toHaveBeenCalledTimes(1);

    await act(async () => {
      vi.advanceTimersByTime(65_000);
      await Promise.resolve();
    });
    expect(NotificationService.getAll).toHaveBeenCalledTimes(1);

    act(() => {
      mockRealtime.emitNotification({
        id: "n-live-1",
        type: "ChatMessageReceived",
        title: "New message from Marten",
        body: "Kohtume kell 8",
        linkUrl: "/transportneeds/need-99",
        relatedTransportId: "tr-99",
        isRead: false,
        readAt: null,
        createdAt: "2026-12-08T11:00:00Z",
      });
    });

    expect(screen.getByRole("button", { name: /Teavitused \(1 lugemata\)/i })).toBeInTheDocument();
  });

  it("falls back to 30s polling when SignalR connection is unavailable", async () => {
    vi.useFakeTimers();
    mockRealtime.setStatus("disconnected");
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 0,
        page: 1,
        pageSize: 30,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
        items: [],
      },
    });

    render(
      <MemoryRouter>
        <NotificationBell jwt="fake-jwt" />
      </MemoryRouter>
    );

    await act(async () => {
      await Promise.resolve();
    });
    expect(NotificationService.getAll).toHaveBeenCalledTimes(1);

    await act(async () => {
      vi.advanceTimersByTime(30_100);
      await Promise.resolve();
    });
    expect(NotificationService.getAll).toHaveBeenCalledTimes(2);
  });

  it("deep-links ChatMessageReceived notifications with ?openChat={transportId}", async () => {
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 1,
        page: 1,
        pageSize: 30,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
        items: [
          {
            id: "n-chat-1",
            type: "ChatMessageReceived",
            title: "New message from Kalle",
            body: "Kohtume kell 8",
            linkUrl: "/transportoffers/offer-42",
            relatedTransportId: "tr-42",
            isRead: false,
            readAt: null,
            createdAt: "2026-12-09T10:00:00Z",
          },
        ],
      },
    });
    vi.mocked(NotificationService.markAsRead).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        id: "n-chat-1",
        type: "ChatMessageReceived",
        title: "New message from Kalle",
        body: "Kohtume kell 8",
        linkUrl: "/transportoffers/offer-42",
        relatedTransportId: "tr-42",
        isRead: true,
        readAt: "2026-12-09T10:01:00Z",
        createdAt: "2026-12-09T10:00:00Z",
      },
    });

    const user = userEvent.setup();
    const OfferRouteCapture = () => {
      const location = useLocation();
      return <div>Offer Chat Target {location.search}</div>;
    };

    render(
      <MemoryRouter initialEntries={["/"]}>
        <NotificationBell jwt="fake-jwt" />
        <Routes>
          <Route path="/" element={<div>Home</div>} />
          <Route path="/transportoffers/offer-42" element={<OfferRouteCapture />} />
        </Routes>
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /Teavitused \(1 lugemata\)/i }));
    await user.click(await screen.findByText("New message from Kalle"));

    expect(await screen.findByText("Offer Chat Target ?openChat=tr-42")).toBeInTheDocument();
    expect(NotificationService.markAsRead).toHaveBeenCalledWith("n-chat-1", "fake-jwt");
  });
});
