import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { vi } from "vitest";
import type {
  MatchStatusChangedEvent,
  RideCheckInUpdatedEvent,
  RideLocationUpdatedEvent,
  ScheduleItemModel,
} from "../../api/types";
import UpcomingRidesSidebar from "../../components/schedule/UpcomingRidesSidebar";
import { AppContextProvider } from "../../context/AppContext";
import { ReviewService } from "../../services/ReviewService";
import { TransportService } from "../../services/TransportService";
import MySchedule from "./MySchedule";

const mockScheduleRealtime = vi.hoisted(() => {
  const checkInListeners = new Set<(e: RideCheckInUpdatedEvent) => void>();
  const locationListeners = new Set<(e: RideLocationUpdatedEvent) => void>();
  const matchStatusListeners = new Set<(e: MatchStatusChangedEvent) => void>();
  const reconnectListeners = new Set<() => void>();

  return {
    emitRideCheckIn: (e: RideCheckInUpdatedEvent) => {
      for (const l of checkInListeners) l(e);
    },
    emitRideLocation: (e: RideLocationUpdatedEvent) => {
      for (const l of locationListeners) l(e);
    },
    emitMatchStatus: (e: MatchStatusChangedEvent) => {
      for (const l of matchStatusListeners) l(e);
    },
    reset: () => {
      checkInListeners.clear();
      locationListeners.clear();
      matchStatusListeners.clear();
      reconnectListeners.clear();
    },
    service: {
      getStatus: () => "connected" as const,
      onStatusChange: vi.fn((cb: (s: "connected") => void) => {
        cb("connected");
        return () => {};
      }),
      onReconnected: vi.fn((cb: () => void) => {
        reconnectListeners.add(cb);
        return () => reconnectListeners.delete(cb);
      }),
      subscribeMatchStatusChanged: vi.fn(
        (_jwt: string, cb: (e: MatchStatusChangedEvent) => void) => {
          matchStatusListeners.add(cb);
          return () => matchStatusListeners.delete(cb);
        }
      ),
      subscribeRideCheckInUpdated: vi.fn(
        (_jwt: string, cb: (e: RideCheckInUpdatedEvent) => void) => {
          checkInListeners.add(cb);
          return () => checkInListeners.delete(cb);
        }
      ),
      subscribeRideLocationUpdated: vi.fn(
        (_jwt: string, cb: (e: RideLocationUpdatedEvent) => void) => {
          locationListeners.add(cb);
          return () => locationListeners.delete(cb);
        }
      ),
      subscribeNotifications: vi.fn(() => () => {}),
      subscribeRideChat: vi.fn(() => () => {}),
    },
  };
});

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: mockScheduleRealtime.service,
}));

const sampleSchedule: ScheduleItemModel[] = [
  {
    acceptedPaymentMethods: ["Cash"],
    id: "match-1",
    targetAdId: "offer-1",
    targetAdType: "Offer",
    role: "Driver",
    status: "Accepted",
    originCity: "Tallinn",
    originAddress: "Viru 1",
    destinationCity: "Tartu",
    destinationAddress: "Raekoja 1",
    startAt: "2026-12-20T10:00:00Z",
    price: 15,
    seatCount: 2,
    counterpartUserId: "user-kati",
    counterpartName: "Kati Kask",
    counterpartPhoneNumber: "+372 5111 2222",
    vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: "123ABC" },
    unreadMessageCount: 0,
    canDecide: false,
    canReview: false,
    hasReviewed: false,
    canComplete: false,
    canReportNoShow: false,
    canDisputeNoShow: false,
    hasDisputedNoShow: false,
    canConfirmAttendance: false,
    canCheckIn: false,
    canShareLiveLocation: false,
  },
  {
    acceptedPaymentMethods: ["Cash"],
    id: "need-2",
    targetAdId: "need-2",
    targetAdType: "Need",
    role: "Passenger",
    status: "Open",
    originCity: "Pärnu",
    originAddress: "Rüütli 5",
    destinationCity: "Tallinn",
    destinationAddress: "Viru 2",
    startAt: "2026-12-22T09:00:00Z",
    price: 10,
    seatCount: 1,
    counterpartName: null,
    unreadMessageCount: 0,
    canDecide: false,
    canReview: false,
    hasReviewed: false,
    canComplete: false,
    canReportNoShow: false,
    canDisputeNoShow: false,
    hasDisputedNoShow: false,
    canConfirmAttendance: false,
    canCheckIn: false,
    canShareLiveLocation: false,
  },
];

describe("MySchedule page & UpcomingRidesSidebar", () => {
  beforeEach(() => {
    mockScheduleRealtime.reset();
    vi.spyOn(TransportService, "getScheduleNeedsActionCount").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 0 },
    });
    vi.spyOn(TransportService, "getFrequentRoutes").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
  });

  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders driver and passenger schedule items with statuses and detail links", async () => {
    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: sampleSchedule,
        page: 1,
        pageSize: 50,
        totalCount: sampleSchedule.length,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText(/Tallinn → Tartu/i)).not.toHaveLength(0);
    const counterpartLinks = screen.getAllByRole("link", { name: "Kati Kask" });
    expect(counterpartLinks).not.toHaveLength(0);
    expect(counterpartLinks[0]).toHaveAttribute("href", "/users/user-kati");
    expect(screen.getAllByText(/Kinnitatud/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Avatud/i)).not.toHaveLength(0);

    const viewLinks = screen.getAllByRole("link", { name: /^Vaata$/i });
    expect(viewLinks.some((el) => el.getAttribute("href") === "/transportoffers/offer-1")).toBe(
      true
    );
    expect(viewLinks.some((el) => el.getAttribute("href") === "/transportneeds/need-2")).toBe(true);
  });

  it("shows empty state when user has no upcoming rides", async () => {
    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 50,
        totalCount: 0,
        totalPages: 0,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText(/Sul ei ole hetkel ühtegi eelseisvat sõitu/i)
    ).toBeInTheDocument();
  });

  it("renders UpcomingRidesSidebar only when authenticated", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: sampleSchedule,
        page: 1,
        pageSize: 5,
        totalCount: sampleSchedule.length,
        totalPages: 1,
      },
    });

    const { unmount } = render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );
    expect(screen.queryByText(/Järgmised sõidud/i)).not.toBeInTheDocument();
    unmount();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    expect(await screen.findByText(/Tallinn → Tartu/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Vaata kogu plaani/i })).toHaveAttribute(
      "href",
      "/my-schedule"
    );
  });

  it("displays error alert in UpcomingRidesSidebar when schedule fetch fails", async () => {
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: false,
      statusCode: 500,
      messages: ["Serveri viga"],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Serveri viga/i)).toBeInTheDocument();
    expect(screen.queryByText(/Eelseisvaid sõite pole/i)).not.toBeInTheDocument();
  });

  it("highlights pending reviews and opens ReviewDialog automatically from reviewTransportId deep link", async () => {
    const completedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "completed-match-1",
      targetAdId: "offer-99",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Completed",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Pärnu",
      destinationAddress: "Rüütli 1",
      startAt: "2026-12-01T10:00:00Z",
      price: 12,
      seatCount: 1,
      counterpartName: "Mari Mets",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: true,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockImplementation(async (_jwt, _page, _pageSize, _includePast, _signal, options) => {
        if (options?.needsReview) {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [completedItem],
              page: 1,
              pageSize: 50,
              totalCount: 1,
              totalPages: 1,
            },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [],
            page: 1,
            pageSize: 50,
            totalCount: 0,
            totalPages: 0,
          },
        };
      });
    vi.spyOn(ReviewService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-1",
        transportId: "completed-match-1",
        reviewerId: "user-1",
        reviewerName: "Jaan Tamm",
        revieweeId: "user-2",
        rating: 5,
        isPublished: false,
        publishedAt: null,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={["/my-schedule?reviewTransportId=completed-match-1"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Banner and pending badge highlight the unreviewed completed ride
    expect(
      await screen.findByText(/Sul on 1 lõpetatud sõit, mis ootab sinu hinnangut/i)
    ).toBeInTheDocument();
    expect(screen.getByText(/14 päeva jooksul pärast väljumist/i)).toBeInTheDocument();
    expect(screen.getAllByText(/Ootab hinnangut/i)).not.toHaveLength(0);

    // Deep link opens ReviewDialog automatically for the completed ride
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Hinda sõitu")).toBeInTheDocument();
    expect(within(dialog).getByText("Mari Mets")).toBeInTheDocument();

    // Submit review and verify pending highlight clears
    await user.click(screen.getByRole("button", { name: /Saada hinnang/i }));
    await waitFor(() => {
      expect(ReviewService.create).toHaveBeenCalledWith(
        { transportId: "completed-match-1", rating: 5, comment: null },
        "jwt-123"
      );
    });
    expect(await screen.findByText(/Aitäh! Sinu hinnang on salvestatud/i)).toBeInTheDocument();
    expect(
      screen.queryByText(/Sul on 1 lõpetatud sõit, mis ootab sinu hinnangut/i)
    ).not.toBeInTheDocument();
    expect(screen.getAllByText(/Hinnatud/i)).not.toHaveLength(0);
    expect(await screen.findByRole("tab", { name: /Ootab hinnangut/i })).toHaveAttribute(
      "aria-selected",
      "true"
    );
    expect(pagedSpy).toHaveBeenCalledTimes(1);
    expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, true, expect.any(AbortSignal), {
      timeframe: "past",
      needsReview: true,
    });
  });

  it("paginates through more than 50 schedule items across pages", async () => {
    const user = userEvent.setup();
    const makeItem = (index: number): ScheduleItemModel => ({
      acceptedPaymentMethods: ["Cash"],
      id: `sched-${index}`,
      targetAdId: `ad-${index}`,
      targetAdType: "Offer",
      role: "Driver",
      status: "Open",
      originCity: `City${index}`,
      originAddress: `Street ${index}`,
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 2",
      startAt: "2026-12-20T10:00:00Z",
      price: 12,
      seatCount: 2,
      counterpartName: null,
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    });

    const page1Items = Array.from({ length: 50 }, (_, i) => makeItem(i + 1));
    const page2Items = Array.from({ length: 8 }, (_, i) => makeItem(i + 51));

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockImplementation(async (_jwt, page) => {
        if (page === 2) {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: page2Items,
              page: 2,
              pageSize: 50,
              totalCount: 58,
              totalPages: 2,
            },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: page1Items,
            page: 1,
            pageSize: 50,
            totalCount: 58,
            totalPages: 2,
          },
        };
      });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText(/City1 → Tartu/i)).not.toHaveLength(0);
    expect(screen.getByText("Kuvatakse 50 / 58")).toBeInTheDocument();

    const page2Button = screen.getByRole("button", { name: "Go to page 2" });
    await user.click(page2Button);

    expect(await screen.findAllByText(/City51 → Tartu/i)).not.toHaveLength(0);
    expect(screen.getByText("Kuvatakse 8 / 58")).toBeInTheDocument();
    expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 2, 50, false, expect.any(AbortSignal), {
      timeframe: "upcoming",
    });
  });

  it("allows cancelling an accepted ride from MySchedule with <24h warning and optional reason", async () => {
    const user = userEvent.setup();
    const soonStartAt = new Date(Date.now() + 5 * 60 * 60 * 1000).toISOString();
    const acceptedSoon: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-soon-1",
      targetAdId: "offer-soon-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: soonStartAt,
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-drv",
      counterpartName: "Jaan Tamm",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [acceptedSoon],
          page: 1,
          pageSize: 50,
          totalCount: 1,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [],
          page: 1,
          pageSize: 50,
          totalCount: 0,
          totalPages: 0,
        },
      });

    const cancelSpy = vi.spyOn(TransportService, "cancel").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-soon-1",
        transportNeedId: "need-1",
        transportOfferId: "offer-soon-1",
        submitterUserId: "user-1",
        status: "Cancelled",
        createdAt: "2026-12-01T00:00:00Z",
        personCount: 1,
        availableSeatCount: 3,
        price: 15,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        canDecide: false,
        canCancel: false,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 0,
        instantBookFallback: false,
        cancellationReason: "Sõit jäi ära",
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const moreButtons = await screen.findAllByRole("button", { name: /Rohkem tegevusi/i });
    await user.click(moreButtons[0]);
    await user.click(await screen.findByRole("menuitem", { name: /^Tühista$/i }));

    const dialog = await screen.findByRole("dialog");
    expect(
      within(dialog).getByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).toBeInTheDocument();

    await user.type(within(dialog).getByLabelText(/Tühistamise põhjus/i), "Sõit jäi ära");
    await user.click(within(dialog).getByRole("button", { name: /^Tühista taotlus$/i }));

    await waitFor(() => {
      expect(cancelSpy).toHaveBeenCalledWith("match-soon-1", "jwt-123", "Sõit jäi ära");
      expect(pagedSpy).toHaveBeenCalledTimes(2);
    });
    expect(await screen.findByText(/Taotlus on tühistatud/i)).toBeInTheDocument();
  });

  it("renders Expired and NoShow badges and supports ride-day completion and no-show reporting", async () => {
    const user = userEvent.setup();
    const pastAcceptedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-past-1",
      targetAdId: "offer-past-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-01T09:00:00Z",
      price: 12,
      seatCount: 1,
      counterpartUserId: "user-drv",
      counterpartName: "Jaan Tamm",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: true,
      canReportNoShow: true,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const expiredItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-exp-1",
      targetAdId: "offer-exp-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Expired",
      originCity: "Pärnu",
      originAddress: "",
      destinationCity: "Tallinn",
      destinationAddress: "",
      startAt: "2026-12-01T08:00:00Z",
      price: 10,
      seatCount: 1,
      counterpartUserId: "user-drv2",
      counterpartName: "Mari Mets",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const noShowItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-ns-1",
      targetAdId: "offer-ns-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "NoShow",
      originCity: "Tartu",
      originAddress: "Raekoja 1",
      destinationCity: "Narva",
      destinationAddress: "Kesk 1",
      startAt: "2026-12-01T07:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-pas",
      counterpartName: "Kati Kask",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [pastAcceptedItem, expiredItem, noShowItem],
          page: 1,
          pageSize: 50,
          totalCount: 3,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              ...pastAcceptedItem,
              status: "Completed",
              canComplete: false,
              canReportNoShow: true,
              canDisputeNoShow: false,
              hasDisputedNoShow: false,
              canReview: true,
            },
            expiredItem,
            noShowItem,
          ],
          page: 1,
          pageSize: 50,
          totalCount: 3,
          totalPages: 1,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [
            {
              ...pastAcceptedItem,
              status: "NoShow",
              canComplete: false,
              canReportNoShow: false,
              canDisputeNoShow: false,
              hasDisputedNoShow: false,
              canReview: false,
            },
            expiredItem,
            noShowItem,
          ],
          page: 1,
          pageSize: 50,
          totalCount: 3,
          totalPages: 1,
        },
      });

    const completeSpy = vi.spyOn(TransportService, "complete").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-past-1",
        transportNeedId: "need-past-1",
        transportOfferId: "offer-past-1",
        submitterUserId: "user-1",
        status: "Completed",
        createdAt: "2026-12-01T00:00:00Z",
        personCount: 1,
        availableSeatCount: 3,
        price: 12,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        canDecide: false,
        canCancel: false,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 0,
        instantBookFallback: false,
      },
    });
    const noShowSpy = vi.spyOn(TransportService, "reportNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-past-1",
        transportNeedId: "need-past-1",
        transportOfferId: "offer-past-1",
        submitterUserId: "user-1",
        status: "NoShow",
        createdAt: "2026-12-01T00:00:00Z",
        personCount: 1,
        availableSeatCount: 3,
        price: 12,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        canDecide: false,
        canCancel: false,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 0,
        instantBookFallback: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText(/^Aegunud$/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/^Ei ilmunud kohale$/i)).not.toHaveLength(0);

    const completeButtons = screen.getAllByRole("button", { name: /^Kinnita sõit tehtuks$/i });
    await user.click(completeButtons[0]);

    await waitFor(() => {
      expect(completeSpy).toHaveBeenCalledWith("match-past-1", "jwt-123");
      expect(pagedSpy).toHaveBeenCalledTimes(2);
    });
    expect(
      await screen.findByText(/Sõit on märgitud lõpetatuks\. Saad nüüd kaaslasele hinnangu anda\./i)
    ).toBeInTheDocument();

    const moreButtons = screen.getAllByRole("button", { name: /Rohkem tegevusi/i });
    await user.click(moreButtons[0]);
    await user.click(await screen.findByRole("menuitem", { name: /^Teata mitteilmumisest$/i }));

    const dialog = await screen.findByRole("dialog");
    await user.type(
      within(dialog).getByLabelText(/Lisainfo \(valikuline\)/i),
      "Juht ei ilmunud kohale"
    );
    await user.click(within(dialog).getByRole("button", { name: /^Esita mitteilmumise teade$/i }));

    await waitFor(() => {
      expect(noShowSpy).toHaveBeenCalledWith("match-past-1", "jwt-123", "Juht ei ilmunud kohale");
      expect(pagedSpy).toHaveBeenCalledTimes(3);
    });
    expect(await screen.findByText(/Mitteilmumine on registreeritud\./i)).toBeInTheDocument();
  });

  it("exposes Upcoming, Past, Cancelled/Declined, and Needs Review tabs and renders price, seatCount, and cancellationReason", async () => {
    const user = userEvent.setup();
    const cancelledItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-canc-1",
      targetAdId: "offer-canc-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Cancelled",
      originCity: "Pärnu",
      originAddress: "",
      destinationCity: "Tallinn",
      destinationAddress: "",
      startAt: "2026-12-22T10:00:00Z",
      price: 18,
      seatCount: 2,
      counterpartUserId: "user-drv",
      counterpartName: "Jaan Tamm",
      cancellationReason: "Sõiduk läks katki",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const deniedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-den-1",
      targetAdId: "offer-den-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Denied",
      originCity: "Narva",
      originAddress: "",
      destinationCity: "Tartu",
      destinationAddress: "",
      startAt: "2026-12-23T11:00:00Z",
      price: 22,
      seatCount: 1,
      counterpartUserId: "user-drv2",
      counterpartName: "Mari Mets",
      cancellationReason: null,
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const needsReviewItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-nr-1",
      targetAdId: "offer-nr-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Completed",
      originCity: "Tartu",
      originAddress: "",
      destinationCity: "Tallinn",
      destinationAddress: "",
      startAt: "2026-12-01T11:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-drv3",
      counterpartName: "Peeter Paat",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: true,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockImplementation(async (_jwt, _page, _pageSize, _includePast, _signal, options) => {
        if (options?.status === "CancelledOrDenied") {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [cancelledItem, deniedItem],
              page: 1,
              pageSize: 50,
              totalCount: 2,
              totalPages: 1,
            },
          };
        }
        if (options?.needsReview) {
          return {
            ok: true,
            statusCode: 200,
            data: { items: [needsReviewItem], page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
          };
        }
        if (options?.timeframe === "past") {
          return {
            ok: true,
            statusCode: 200,
            data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: { items: sampleSchedule, page: 1, pageSize: 50, totalCount: 2, totalPages: 1 },
        };
      });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByText(/2 kohta • 15 €/i)).not.toHaveLength(0);
    expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, false, expect.any(AbortSignal), {
      timeframe: "upcoming",
    });

    // Switch to Cancelled / Declined tab
    await user.click(screen.getByRole("tab", { name: /Tühistatud \/ Keeldutud/i }));
    await waitFor(() => {
      expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, true, expect.any(AbortSignal), {
        timeframe: "all",
        status: "CancelledOrDenied",
      });
    });
    expect(await screen.findAllByText(/Sõiduk läks katki/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/2 kohta • 18 €/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Keeldutud/i)).not.toHaveLength(0);

    // Switch to Needs review tab
    await user.click(screen.getByRole("tab", { name: /Ootab hinnangut/i }));
    await waitFor(() => {
      expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, true, expect.any(AbortSignal), {
        timeframe: "past",
        needsReview: true,
      });
    });
    expect(await screen.findAllByText(/Tartu → Tallinn/i)).not.toHaveLength(0);

    // Switch to Past tab -> shows empty past message
    await user.click(screen.getByRole("tab", { name: /Möödunud/i }));
    await waitFor(() => {
      expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, true, expect.any(AbortSignal), {
        timeframe: "past",
      });
    });
    expect(await screen.findByText(/Sul ei ole veel ühtegi möödunud sõitu\./i)).toBeInTheDocument();
  });

  it("supports Role filter buttons, Needs Action tab with badge, ride-day details (addresses, vehicle, tel:), and inline Accept/Decline", async () => {
    const user = userEvent.setup();
    const pendingDriverItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-pending-1",
      targetAdId: "offer-pending-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Submitted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-25T10:00:00Z",
      price: 14,
      seatCount: 2,
      counterpartUserId: "user-pas",
      counterpartName: "Mari Mets",
      counterpartPhoneNumber: null,
      vehicle: null,
      unreadMessageCount: 1,
      canDecide: true,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    const countSpy = vi.spyOn(TransportService, "getScheduleNeedsActionCount").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 1 },
    });

    const pagedSpy = vi
      .spyOn(TransportService, "getSchedulePaged")
      .mockImplementation(async (_jwt, _page, _pageSize, _includePast, _signal, options) => {
        if (options?.needsAction) {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [pendingDriverItem],
              page: 1,
              pageSize: 50,
              totalCount: 1,
              totalPages: 1,
            },
          };
        }
        if (options?.role === "Driver") {
          return {
            ok: true,
            statusCode: 200,
            data: {
              items: [sampleSchedule[0], pendingDriverItem],
              page: 1,
              pageSize: 50,
              totalCount: 2,
              totalPages: 1,
            },
          };
        }
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [sampleSchedule[0], pendingDriverItem],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 1,
          },
        };
      });

    const acceptSpy = vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-pending-1",
        transportNeedId: "need-p",
        transportOfferId: "offer-pending-1",
        submitterUserId: "user-pas",
        status: "Accepted",
        createdAt: "2026-12-01T00:00:00Z",
        personCount: 2,
        availableSeatCount: 3,
        price: 14,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        canDecide: false,
        canCancel: true,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 1,
        instantBookFallback: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Accepted item shows destination address, vehicle, and tel: link
    expect(await screen.findAllByText(/Viru 1 → Raekoja 1/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Skoda Octavia \(123ABC\)/i)).not.toHaveLength(0);
    const phoneLinks = screen.getAllByRole("link", { name: "+372 5111 2222" });
    expect(phoneLinks[0]).toHaveAttribute("href", "tel:+372 5111 2222");

    // Needs Action tab displays badge count 1
    const needsActionTab = screen.getByRole("tab", { name: /Vajab tegevust/i });
    expect(within(needsActionTab).getByText("1")).toBeInTheDocument();

    // Clicking Driver role filter passes role: "Driver"
    await user.click(screen.getByRole("button", { name: /^Olen juht$/i }));
    await waitFor(() => {
      expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, false, expect.any(AbortSignal), {
        timeframe: "upcoming",
        role: "Driver",
      });
    });

    // Switch to Needs Action tab: queries server-side needsAction=true filter
    await user.click(needsActionTab);
    await waitFor(() => {
      expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, false, expect.any(AbortSignal), {
        timeframe: "upcoming",
        needsAction: true,
        role: "Driver",
      });
      expect(countSpy).toHaveBeenCalledWith("jwt-123", "Driver", expect.any(AbortSignal));
    });

    // Inline Accept triggers TransportService.accept
    const acceptButtons = await screen.findAllByRole("button", { name: /^Kinnita$/i });
    await user.click(acceptButtons[0]);
    await waitFor(() => {
      expect(acceptSpy).toHaveBeenCalledWith("match-pending-1", "jwt-123");
    });
    expect(await screen.findByText(/Broneering on kinnitatud/i)).toBeInTheDocument();
  });

  it("loads and updates Needs Action badge count from server when landing on Past tab and switching role", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    const countSpy = vi
      .spyOn(TransportService, "getScheduleNeedsActionCount")
      .mockImplementation(async (_jwt, role) => ({
        ok: true,
        statusCode: 200,
        data: { count: role === "Driver" ? 2 : 5 },
      }));

    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=past"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const needsActionTab = await screen.findByRole("tab", { name: /Vajab tegevust/i });
    await waitFor(() => {
      expect(within(needsActionTab).getByText("5")).toBeInTheDocument();
    });
    expect(countSpy).toHaveBeenCalledWith("jwt-123", undefined, expect.any(AbortSignal));

    await user.click(screen.getByRole("button", { name: /^Olen juht$/i }));
    await waitFor(() => {
      expect(within(needsActionTab).getByText("2")).toBeInTheDocument();
    });
    expect(countSpy).toHaveBeenCalledWith("jwt-123", "Driver", expect.any(AbortSignal));
  });

  it("shows Add to Calendar and Share Trip Status controls only for Accepted rides", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: sampleSchedule,
        page: 1,
        pageSize: 50,
        totalCount: sampleSchedule.length,
        totalPages: 1,
      },
    });
    const shareSpy = vi.spyOn(TransportService, "createOrGetShareLink").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        token: "sched-tok-1",
        sharePath: "/trip/sched-tok-1",
        shareUrl: "https://rideshare.ee/trip/sched-tok-1",
        expiresAtUtc: "2026-12-21T10:00:00Z",
        createdAtUtc: "2026-12-19T10:00:00Z",
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const calButtons = await screen.findAllByRole("button", { name: /^Lisa kalendrisse$/i });
    const shareButtons = screen.getAllByRole("button", { name: /^Jaga sõidu staatust$/i });
    // Desktop + mobile view render for the single Accepted item (not for the Open item)
    expect(calButtons).toHaveLength(2);
    expect(shareButtons).toHaveLength(2);

    await user.click(shareButtons[0]);
    await waitFor(() => {
      expect(shareSpy).toHaveBeenCalledWith("match-1", "jwt-123");
    });
    expect(await screen.findByRole("textbox", { name: /Sõidu turvalink/i })).toHaveValue(
      `${window.location.origin}/trip/sched-tok-1`
    );
  });

  it("allows reported participant to dispute a no-show from MySchedule and shows disputed badge", async () => {
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getScheduleNeedsActionCount").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 0 },
    });
    vi.spyOn(TransportService, "getFrequentRoutes").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const noShowItem = {
      id: "match-ns-disp",
      targetAdId: "ad-ns-disp",
      targetAdType: "Offer" as const,
      role: "Driver" as const,
      status: "NoShow" as const,
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-01T10:00:00Z",
      price: 12,
      acceptedPaymentMethods: ["Cash"] as ("Cash" | "BankTransfer")[],
      seatCount: 1,
      counterpartUserId: "pax-1",
      counterpartName: "Liina Lepp",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: true,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const disputedItem = {
      ...noShowItem,
      canDisputeNoShow: false,
      hasDisputedNoShow: true,
    };

    vi.spyOn(TransportService, "getSchedulePaged")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [noShowItem], page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { items: [disputedItem], page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
      });

    const disputeSpy = vi.spyOn(TransportService, "disputeNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-ns-disp",
        transportNeedId: "n-1",
        transportOfferId: "ad-ns-disp",
        submitterUserId: "pax-1",
        status: "NoShow",
        createdAt: "2026-12-01T08:00:00Z",
        personCount: 1,
        availableSeatCount: 2,
        price: 12,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: false,
        canDecide: false,
        canCancel: false,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: true,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: false,
        canCheckIn: false,
        unreadMessageCount: 0,
        instantBookFallback: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=past"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Tõnis", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const disputeButtons = await screen.findAllByRole("button", {
      name: /^Vaidlustan mitteilmumise$/i,
    });
    await user.click(disputeButtons[0]);

    await user.type(
      await screen.findByPlaceholderText(/Selgita, mis juhtus/i),
      "Sõit toimus õigeaegselt"
    );
    await user.click(screen.getByRole("button", { name: /^Esita vaie$/i }));

    await waitFor(() => {
      expect(disputeSpy).toHaveBeenCalledWith(
        "match-ns-disp",
        "jwt-123",
        "Sõit toimus õigeaegselt"
      );
    });
    expect(
      await screen.findByText(/Mitteilmumise vaie on moderaatoritele esitatud/i)
    ).toBeInTheDocument();
    expect((await screen.findAllByText("Mitteilmumine vaidlustatud")).length).toBeGreaterThan(0);
  });

  it("renders ride-day check-in chips on Accepted rides, updates live via SignalR, and enforces read-only guard on Completed/Cancelled", async () => {
    const user = userEvent.setup();
    const acceptedCheckInItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-sched-ci-1",
      targetAdId: "offer-sched-ci-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-13T18:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-pas",
      counterpartName: "Kati Kask",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: true,
      canCheckIn: true,
      canShareLiveLocation: false,
      driverCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
      passengerCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
    };

    const cancelledItem: ScheduleItemModel = {
      ...acceptedCheckInItem,
      id: "match-sched-canc-1",
      status: "Cancelled",
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
      passengerCheckIn: {
        status: "OnTheWay",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T16:00:00Z",
      },
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [acceptedCheckInItem, cancelledItem],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });

    const checkInSpy = vi.spyOn(TransportService, "checkIn").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-sched-ci-1",
        transportNeedId: "need-ci-1",
        transportOfferId: "offer-sched-ci-1",
        submitterUserId: "user-pas",
        status: "Accepted",
        createdAt: "2026-12-13T10:00:00Z",
        personCount: 1,
        availableSeatCount: 3,
        price: 15,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        canDecide: false,
        canCancel: true,
        canComplete: false,
        canReportNoShow: false,
        canDisputeNoShow: false,
        hasDisputedNoShow: false,
        canReview: false,
        hasReviewed: false,
        canConfirmAttendance: true,
        canCheckIn: true,
        driverCheckIn: {
          status: "OnTheWay",
          delayMinutes: null,
          updatedAtUtc: "2026-12-13T16:30:00Z",
        },
        passengerCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
        unreadMessageCount: 0,
        instantBookFallback: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Desktop + mobile render check-in chips ONLY for the Accepted item in window (2 sets, not for Cancelled)
    const onTheWayChips = await screen.findAllByRole("button", { name: /^Olen teel$/i });
    expect(onTheWayChips).toHaveLength(2);
    expect(screen.queryByText(/Reisija: Teel/i)).not.toBeInTheDocument();

    await user.click(onTheWayChips[0]);
    await waitFor(() => {
      expect(checkInSpy).toHaveBeenCalledWith(
        "match-sched-ci-1",
        { status: "OnTheWay", delayMinutes: null },
        "jwt-123"
      );
    });
    expect(await screen.findByText(/Sõidupäeva olek on uuendatud/i)).toBeInTheDocument();

    // SignalR RideCheckInUpdated from passenger renders counterpart status pill in real time
    act(() => {
      mockScheduleRealtime.emitRideCheckIn({
        transportId: "match-sched-ci-1",
        transportNeedId: "need-ci-1",
        transportOfferId: "offer-sched-ci-1",
        participantRole: "Passenger",
        actorUserId: "user-pas",
        status: "RunningLate",
        delayMinutes: 10,
        updatedAtUtc: "2026-12-13T16:32:00Z",
      });
    });

    expect(await screen.findAllByText(/Reisija: Hilineb ~10 min/i)).not.toHaveLength(0);

    // SignalR MatchStatusChanged -> Completed switches item to read-only (hides interactive check-in chips)
    act(() => {
      mockScheduleRealtime.emitMatchStatus({
        transportId: "match-sched-ci-1",
        transportNeedId: "need-ci-1",
        transportOfferId: "offer-sched-ci-1",
        status: "Completed",
        occurredAtUtc: "2026-12-13T18:10:00Z",
      });
    });

    await waitFor(() => {
      expect(screen.queryByRole("button", { name: /^Olen teel$/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /^Pealevõtmiskohas$/i })).not.toBeInTheDocument();
    });
  });

  it("displays 24h attendance confirmation controls, awaiting badges, live SignalR Confirmed updates, and transitions to ride-day check-in", async () => {
    const user = userEvent.setup();
    const confirmWindowItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-sched-confirm-1",
      targetAdId: "offer-sched-confirm-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-14T10:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-pas",
      counterpartName: "Kati Kask",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: true,
      canCheckIn: false,
      canShareLiveLocation: false,
      driverCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
      passengerCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
    };

    const rideDayConfirmedItem: ScheduleItemModel = {
      ...confirmWindowItem,
      id: "match-sched-confirm-2",
      targetAdId: "offer-sched-confirm-2",
      originCity: "Pärnu",
      destinationCity: "Tallinn",
      canConfirmAttendance: true,
      canCheckIn: true,
      driverCheckIn: {
        status: "Confirmed",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T18:00:00Z",
      },
      passengerCheckIn: {
        status: "Confirmed",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T18:05:00Z",
      },
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [confirmWindowItem, rideDayConfirmedItem],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });

    const checkInSpy = vi
      .spyOn(TransportService, "checkIn")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          acceptedPaymentMethods: ["Cash"],
          id: "match-sched-confirm-1",
          transportNeedId: "need-cnf-1",
          transportOfferId: "offer-sched-confirm-1",
          submitterUserId: "user-pas",
          status: "Accepted",
          createdAt: "2026-12-12T10:00:00Z",
          personCount: 1,
          availableSeatCount: 3,
          price: 15,
          priorCompletedRidesWithViewer: 0,
          contactUnlocked: true,
          canDecide: false,
          canCancel: true,
          canComplete: false,
          canReportNoShow: false,
          canDisputeNoShow: false,
          hasDisputedNoShow: false,
          canReview: false,
          hasReviewed: false,
          canConfirmAttendance: true,
          canCheckIn: false,
          driverCheckIn: {
            status: "Confirmed",
            delayMinutes: null,
            updatedAtUtc: "2026-12-13T20:00:00Z",
          },
          passengerCheckIn: { status: "None", delayMinutes: null, updatedAtUtc: null },
          unreadMessageCount: 0,
          instantBookFallback: false,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          acceptedPaymentMethods: ["Cash"],
          id: "match-sched-confirm-2",
          transportNeedId: "need-cnf-2",
          transportOfferId: "offer-sched-confirm-2",
          submitterUserId: "user-pas",
          status: "Accepted",
          createdAt: "2026-12-12T10:00:00Z",
          personCount: 1,
          availableSeatCount: 3,
          price: 15,
          priorCompletedRidesWithViewer: 0,
          contactUnlocked: true,
          canDecide: false,
          canCancel: true,
          canComplete: false,
          canReportNoShow: false,
          canDisputeNoShow: false,
          hasDisputedNoShow: false,
          canReview: false,
          hasReviewed: false,
          canConfirmAttendance: true,
          canCheckIn: true,
          driverCheckIn: {
            status: "OnTheWay",
            delayMinutes: null,
            updatedAtUtc: "2026-12-14T08:30:00Z",
          },
          passengerCheckIn: {
            status: "Confirmed",
            delayMinutes: null,
            updatedAtUtc: "2026-12-13T18:05:00Z",
          },
          unreadMessageCount: 0,
          instantBookFallback: false,
        },
      });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    // 24h window item shows awaiting confirmation pills and "Osalen sõidul" action button
    expect(await screen.findAllByText(/Reisija: Ootab kinnitust/i)).not.toHaveLength(0);
    expect(screen.getAllByText(/Sina: Ootab kinnitust/i)).not.toHaveLength(0);

    const confirmButtons = screen.getAllByRole("button", { name: /^Osalen sõidul$/i });
    expect(confirmButtons).toHaveLength(2); // desktop + mobile

    await user.click(confirmButtons[0]);
    await waitFor(() => {
      expect(checkInSpy).toHaveBeenNthCalledWith(
        1,
        "match-sched-confirm-1",
        { status: "Confirmed", delayMinutes: null },
        "jwt-123"
      );
    });

    // SignalR RideCheckInUpdated from passenger updates counterpart pill from awaiting to Confirmed
    act(() => {
      mockScheduleRealtime.emitRideCheckIn({
        transportId: "match-sched-confirm-1",
        transportNeedId: "need-cnf-1",
        transportOfferId: "offer-sched-confirm-1",
        participantRole: "Passenger",
        actorUserId: "user-pas",
        status: "Confirmed",
        delayMinutes: null,
        updatedAtUtc: "2026-12-13T20:05:00Z",
      });
    });

    await waitFor(() => {
      expect(screen.queryByText(/Reisija: Ootab kinnitust/i)).not.toBeInTheDocument();
    });
    expect(screen.getAllByText(/Reisija: Kinnitatud/i).length).toBeGreaterThanOrEqual(2);

    // Ride in 2h check-in window shows Confirmed pill AND allows transitioning to OnTheWay
    expect(screen.getAllByText(/Sina: Kinnitatud/i)).not.toHaveLength(0);
    const onTheWayButtons = screen.getAllByRole("button", { name: /^Olen teel$/i });
    await user.click(onTheWayButtons[0]);
    await waitFor(() => {
      expect(checkInSpy).toHaveBeenNthCalledWith(
        2,
        "match-sched-confirm-2",
        { status: "OnTheWay", delayMinutes: null },
        "jwt-123"
      );
    });
  });

  it("announces immediate double-blind reveal when second review publishes both", async () => {
    const completedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "completed-match-2",
      targetAdId: "offer-100",
      targetAdType: "Offer",
      role: "Driver",
      status: "Completed",
      originCity: "Tartu",
      originAddress: "Raekoja 1",
      destinationCity: "Tallinn",
      destinationAddress: "Viru 1",
      startAt: "2026-12-01T10:00:00Z",
      price: 14,
      seatCount: 1,
      counterpartName: "Liis Lepp",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: true,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [completedItem],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    vi.spyOn(ReviewService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-2",
        transportId: "completed-match-2",
        reviewerId: "user-1",
        reviewerName: "Jaan Tamm",
        revieweeId: "user-2",
        rating: 5,
        isPublished: true,
        publishedAt: "2026-12-08T00:00:00Z",
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=needsReview"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const rateButtons = await screen.findAllByRole("button", { name: /Hinda sõitu/i });
    await user.click(rateButtons[0]);
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(/Kahepoolne pimehinnang/i)).toBeInTheDocument();

    await user.click(within(dialog).getByRole("button", { name: /Saada hinnang/i }));
    expect(
      await screen.findByText(/mõlemad hinnangud on nüüd profiilidel nähtavad/i)
    ).toBeInTheDocument();
  });

  it("displays localized schedule conflict error when inline accept returns 409 schedule_conflict", async () => {
    const user = userEvent.setup();
    const pendingItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-conflict-1",
      targetAdId: "offer-conflict-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Submitted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-20T10:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-p1",
      counterpartName: "Mari Maasik",
      unreadMessageCount: 0,
      canDecide: true,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [pendingItem],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
      },
    });
    vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: false,
      statusCode: 409,
      errorCode: "schedule_conflict",
      messages: ["You already have an accepted ride overlapping this departure time."],
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=needsAction"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    const acceptButtons = await screen.findAllByRole("button", { name: /^Kinnita$/i });
    await user.click(acceptButtons[0]);

    expect(
      await screen.findByText(/ühel osapoolel on sellel väljumisajal juba teine kinnitatud sõit/i)
    ).toBeInTheDocument();
  });

  it("renders response deadline badge on Submitted schedule items using decisionCutoffAtUtc", async () => {
    const ownerPending: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-deadline-owner",
      targetAdId: "offer-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Submitted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2099-12-20T10:00:00Z",
      decisionCutoffAtUtc: "2099-12-20T09:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-p1",
      counterpartName: "Mari Maasik",
      unreadMessageCount: 0,
      canDecide: true,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const submitterPending: ScheduleItemModel = {
      ...ownerPending,
      id: "match-deadline-submitter",
      role: "Passenger",
      canDecide: false,
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [ownerPending, submitterPending],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect((await screen.findAllByText(/Vasta hiljemalt/i)).length).toBeGreaterThanOrEqual(1);
    expect(screen.getAllByText(/Aegub/i).length).toBeGreaterThanOrEqual(1);
  });

  it("lets drivers toggle live location sharing in the active window and renders/updates live Leaflet map for passengers via SignalR", async () => {
    const user = userEvent.setup();
    const driverActiveItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-live-drv",
      targetAdId: "offer-live-1",
      transportOfferId: "offer-live-1",
      targetAdType: "Offer",
      role: "Driver",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-15T18:00:00Z",
      price: 15,
      seatCount: 1,
      counterpartUserId: "user-p1",
      counterpartName: "Kati Kask",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: true,
      canCheckIn: true,
      canShareLiveLocation: true,
    };

    const passengerActiveItem: ScheduleItemModel = {
      ...driverActiveItem,
      id: "match-live-pax",
      targetAdId: "offer-live-2",
      transportOfferId: "offer-live-2",
      role: "Passenger",
      counterpartUserId: "user-d2",
      counterpartName: "Marten Tamm",
      canShareLiveLocation: false,
    };

    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [driverActiveItem, passengerActiveItem],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });

    const updateLocSpy = vi.spyOn(TransportService, "updateLiveLocation").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        latitude: 59.437,
        longitude: 24.7536,
        heading: 90,
        updatedAtUtc: "2026-12-15T17:30:00Z",
        expiresAtUtc: "2026-12-15T17:45:00Z",
      },
    });
    const stopLocSpy = vi.spyOn(TransportService, "stopLiveLocation").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const clearWatchMock = vi.fn();
    const watchPositionMock = vi.fn(
      (success: PositionCallback, _error?: PositionErrorCallback | null) => {
        success({
          coords: {
            latitude: 59.437,
            longitude: 24.7536,
            heading: 90,
            accuracy: 10,
            altitude: null,
            altitudeAccuracy: null,
            speed: null,
            toJSON: () => ({}),
          },
          timestamp: Date.now(),
          toJSON: () => ({}),
        });
        return 42;
      }
    );

    const originalGeolocation = navigator.geolocation;
    Object.defineProperty(navigator, "geolocation", {
      configurable: true,
      value: {
        watchPosition: watchPositionMock,
        clearWatch: clearWatchMock,
      },
    });

    try {
      render(
        <MemoryRouter initialEntries={["/my-schedule"]}>
          <AppContextProvider
            value={{
              auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <MySchedule />
          </AppContextProvider>
        </MemoryRouter>
      );

      // Driver switch renders (desktop + mobile) ONLY for Driver item with canShareLiveLocation=true
      const shareSwitches = await screen.findAllByRole("switch", {
        name: /Jaga reaalajas asukohta/i,
      });
      expect(shareSwitches).toHaveLength(2);
      expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();

      // Toggle ON starts geolocation watch and calls updateLiveLocation
      await user.click(shareSwitches[0]);
      await waitFor(() => {
        expect(watchPositionMock).toHaveBeenCalledTimes(1);
        expect(updateLocSpy).toHaveBeenCalledWith(
          "offer-live-1",
          { latitude: 59.437, longitude: 24.7536, heading: 90 },
          "jwt-123"
        );
      });

      // Toggle OFF clears watch and calls stopLiveLocation
      const activeSwitches = await screen.findAllByRole("switch", {
        name: /Asukoha jagamine aktiivne/i,
      });
      await user.click(activeSwitches[0]);
      await waitFor(() => {
        expect(clearWatchMock).toHaveBeenCalledWith(42);
        expect(stopLocSpy).toHaveBeenCalledWith("offer-live-1", "jwt-123");
      });

      // SignalR RideLocationUpdated for passenger's ride renders LiveDriverMap (desktop + mobile)
      act(() => {
        mockScheduleRealtime.emitRideLocation({
          transportOfferId: "offer-live-2",
          isActive: true,
          latitude: 58.378,
          longitude: 26.729,
          heading: 180,
          updatedAtUtc: "2026-12-15T17:35:00Z",
          expiresAtUtc: "2026-12-15T17:50:00Z",
        });
      });

      const liveMaps = await screen.findAllByTestId("live-driver-map");
      expect(liveMaps).toHaveLength(2);
      await waitFor(() => {
        expect(liveMaps[0].querySelector(".rideshare-live-driver-icon")).not.toBeNull();
      });

      // SignalR RideLocationUpdated stop removes LiveDriverMap
      act(() => {
        mockScheduleRealtime.emitRideLocation({
          transportOfferId: "offer-live-2",
          isActive: false,
          latitude: null,
          longitude: null,
          heading: null,
          updatedAtUtc: "2026-12-15T17:40:00Z",
          expiresAtUtc: null,
        });
      });

      await waitFor(() => {
        expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();
      });

      // Geolocation permission denied keeps toggle off and shows error alert
      watchPositionMock.mockImplementationOnce((_success, error) => {
        error?.({
          code: 1,
          message: "User denied Geolocation",
          PERMISSION_DENIED: 1,
          POSITION_UNAVAILABLE: 2,
          TIMEOUT: 3,
        });
        return 99;
      });
      const retrySwitches = await screen.findAllByRole("switch", {
        name: /Jaga reaalajas asukohta/i,
      });
      await user.click(retrySwitches[0]);
      expect(await screen.findByText(/Asukohale juurdepääs keelati/i)).toBeInTheDocument();
      expect(retrySwitches[0]).not.toBeChecked();
    } finally {
      Object.defineProperty(navigator, "geolocation", {
        configurable: true,
        value: originalGeolocation,
      });
    }
  });

  it("shows an In progress indicator with inline Confirm Complete and Report No-Show for active post-departure rides in Upcoming", async () => {
    const user = userEvent.setup();
    const activeRide: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-active-1",
      role: "Passenger",
      status: "Accepted",
      startAt: new Date(Date.now() - 2 * 60 * 60 * 1000).toISOString(),
      canComplete: true,
      canReportNoShow: true,
    };
    const futureRide: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-future-1",
      originCity: "Narva",
      startAt: new Date(Date.now() + 24 * 60 * 60 * 1000).toISOString(),
    };

    const pagedSpy = vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [activeRide, futureRide],
        page: 1,
        pageSize: 50,
        totalCount: 2,
        totalPages: 1,
      },
    });
    const noShowSpy = vi.spyOn(TransportService, "reportNoShow").mockResolvedValue({
      ok: true,
      statusCode: 200,
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Desktop table + mobile card each render one indicator for the single active ride.
    expect(await screen.findAllByText("Käimas")).toHaveLength(2);
    expect(pagedSpy).toHaveBeenCalledWith("jwt-123", 1, 50, false, expect.any(AbortSignal), {
      timeframe: "upcoming",
    });
    expect(screen.getAllByRole("button", { name: /^Kinnita sõit tehtuks$/i })).toHaveLength(2);
    const inlineNoShow = screen.getAllByRole("button", { name: /^Teata mitteilmumisest$/i });
    expect(inlineNoShow).toHaveLength(2);

    await user.click(inlineNoShow[0]);
    const dialog = await screen.findByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^Esita mitteilmumise teade$/i }));

    await waitFor(() => {
      expect(noShowSpy).toHaveBeenCalledWith("match-active-1", "jwt-123");
    });
  });

  it("does not show the In progress indicator for active rides outside the Upcoming tab", async () => {
    const departedAccepted: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-past-accepted",
      status: "Accepted",
      startAt: new Date(Date.now() - 8 * 60 * 60 * 1000).toISOString(),
      canComplete: true,
      canReportNoShow: true,
    };
    vi.spyOn(TransportService, "getSchedulePaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [departedAccepted], page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=past"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findAllByRole("button", { name: /^Kinnita sõit tehtuks$/i })).toHaveLength(
      2
    );
    expect(screen.queryByText("Käimas")).not.toBeInTheDocument();
    expect(
      screen.queryByRole("button", { name: /^Teata mitteilmumisest$/i })
    ).not.toBeInTheDocument();
  });

  it("prioritizes confirmed Accepted rides over earlier Open/Submitted items in UpcomingRidesSidebar", async () => {
    const openEarlier: ScheduleItemModel = {
      ...sampleSchedule[1],
      id: "need-early",
      originCity: "Haapsalu",
      destinationCity: "Pärnu",
      startAt: new Date(Date.now() + 60 * 60 * 1000).toISOString(),
    };
    const submittedEarlier: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-submitted",
      status: "Submitted",
      originCity: "Narva",
      destinationCity: "Rakvere",
      startAt: new Date(Date.now() + 2 * 60 * 60 * 1000).toISOString(),
    };
    const activeAccepted: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-accepted",
      status: "Accepted",
      originCity: "Tallinn",
      destinationCity: "Tartu",
      startAt: new Date(Date.now() - 60 * 60 * 1000).toISOString(),
    };
    const laterAccepted: ScheduleItemModel = {
      ...sampleSchedule[0],
      id: "match-accepted-later",
      status: "Accepted",
      originCity: "Kuressaare",
      destinationCity: "Tallinn",
      startAt: new Date(Date.now() + 5 * 60 * 60 * 1000).toISOString(),
    };
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [activeAccepted, openEarlier, submittedEarlier, laterAccepted],
        page: 1,
        pageSize: 5,
        totalCount: 4,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <UpcomingRidesSidebar />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByText(/Tallinn → Tartu/);
    const routes = screen.getAllByText(/ → /).map((el) => el.textContent);
    expect(routes).toEqual([
      "Tallinn → Tartu",
      "Kuressaare → Tallinn",
      "Haapsalu → Pärnu",
      "Narva → Rakvere",
    ]);
    expect(screen.getAllByText("Käimas")).toHaveLength(1);
  });
});
