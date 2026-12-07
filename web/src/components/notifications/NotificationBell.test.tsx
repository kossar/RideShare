import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { NotificationService } from "../../services/NotificationService";
import NotificationBell from "./NotificationBell";

vi.mock("../../services/NotificationService", () => ({
  NotificationService: {
    getAll: vi.fn(),
    markAsRead: vi.fn(),
    markAllAsRead: vi.fn(),
  },
}));

describe("NotificationBell", () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it("displays unread badge, marks single notification read on click, and navigates to link", async () => {
    vi.mocked(NotificationService.getAll).mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        unreadCount: 2,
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
      data: { id: "n-1", isRead: true },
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
        data: { unreadCount: 0, items: [] },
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
      data: { id: "n-review-1", isRead: true },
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
});
