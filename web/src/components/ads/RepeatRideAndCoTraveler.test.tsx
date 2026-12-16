import { act, cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import type {
  FrequentRouteModel,
  PublicUserProfileModel,
  ScheduleItemModel,
  TransportMatchModel,
  TransportOfferModel,
} from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { SnackbarProvider } from "../../context/SnackbarContext";
import MySchedule from "../../containers/schedule/MySchedule";
import PublicProfile from "../../containers/users/PublicProfile";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import { UserService } from "../../services/UserService";
import AdDetailView from "./AdDetailView";
import CloneRideDialog from "./CloneRideDialog";
import FrequentRoutesStrip from "./FrequentRoutesStrip";
import { MatchCard } from "./MatchCard";

vi.mock("../../services/RealtimeService", () => ({
  RealtimeService: {
    getStatus: () => "connected" as const,
    onStatusChange: vi.fn((cb: (s: "connected") => void) => {
      cb("connected");
      return () => {};
    }),
    onReconnected: vi.fn(() => () => {}),
    subscribeMatchStatusChanged: vi.fn(() => () => {}),
    subscribeRideCheckInUpdated: vi.fn(() => () => {}),
    subscribeRideLocationUpdated: vi.fn(() => () => {}),
    subscribeNotifications: vi.fn(() => () => {}),
    subscribeRideChat: vi.fn(() => () => {}),
  },
}));

describe("Repeat-ride cloning, frequent routes, and co-traveler trust badge", () => {
  afterEach(async () => {
    cleanup();
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("CloneRideDialog clones Offer with reverseRoute & copyStopLocations and navigates to new listing", async () => {
    await act(async () => {
      await setAppLanguage("en");
    });
    const user = userEvent.setup();
    const cloneSpy = vi.spyOn(TransportService, "cloneOffer").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "cloned-offer-99",
        userId: "u-1",
        availableSeatCount: 3,
        remainingSeatCount: 3,
        price: 14,
        acceptedPaymentMethods: ["Cash"],
        isAd: true,
        startAt: "2027-01-10T08:00:00Z",
        createdAt: "2026-12-15T10:00:00Z",
        isOwner: true,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        activeMatchCount: 0,
        isOnWaitlist: false,
        waitlistCount: 0,
        instantBookEnabled: false,
        instantBookVerifiedOnly: false,
        instantBookExcludeRecentNoShows: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-ads"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <SnackbarProvider>
            <Routes>
              <Route
                path="/my-ads"
                element={
                  <CloneRideDialog
                    target={{
                      adId: "offer-past-1",
                      adType: "Offer",
                      originCity: "Tallinn",
                      destinationCity: "Tartu",
                      reverseRoute: true,
                      hasStops: true,
                    }}
                    jwt="jwt-1"
                    onClose={vi.fn()}
                  />
                }
              />
              <Route path="/transportoffers/:id" element={<div>Cloned Offer Detail Page</div>} />
            </Routes>
          </SnackbarProvider>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText("Post return trip")).toBeInTheDocument();
    expect(screen.getByText(/Tartu → Tallinn/)).toBeInTheDocument();
    expect(
      screen.getByText(/Stops will be reversed in order with departure offsets/i)
    ).toBeInTheDocument();

    // Uncheck copy intermediate stops
    await user.click(screen.getByRole("checkbox", { name: /Copy intermediate stops/i }));
    await user.click(screen.getByRole("button", { name: /Create listing/i }));

    await waitFor(() => {
      expect(cloneSpy).toHaveBeenCalledWith(
        "offer-past-1",
        expect.objectContaining({
          reverseRoute: true,
          copyStopLocations: false,
        }),
        "jwt-1"
      );
    });
    expect(await screen.findByText("Cloned Offer Detail Page")).toBeInTheDocument();
  });

  it("FrequentRoutesStrip renders frequent routes in EN/ET and launches 1-tap return-trip clone", async () => {
    const user = userEvent.setup();
    const routes: FrequentRouteModel[] = [
      {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        role: "Driver",
        sourceAdType: "Offer",
        sourceAdId: "offer-freq-1",
        typicalPrice: 14,
        typicalSeats: 3,
        tripCount: 4,
        lastTraveledAt: "2026-12-10T08:00:00Z",
      },
      {
        originCity: "Pärnu",
        destinationCity: "Tallinn",
        role: "Passenger",
        sourceAdType: "Need",
        sourceAdId: "need-freq-1",
        typicalPrice: 10,
        typicalSeats: 1,
        tripCount: 1,
        lastTraveledAt: "2026-12-08T08:00:00Z",
      },
    ];
    vi.spyOn(TransportService, "getFrequentRoutes").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: routes,
    });
    const cloneNeedSpy = vi.spyOn(TransportService, "cloneNeed").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "cloned-need-77",
        userId: "u-1",
        personCount: 1,
        price: 10,
        isAd: true,
        startAt: "2027-01-10T08:00:00Z",
        createdAt: "2026-12-15T10:00:00Z",
        isOwner: true,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        activeMatchCount: 0,
      },
    });

    render(
      <MemoryRouter initialEntries={["/"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/" element={<FrequentRoutesStrip />} />
            <Route path="/transportneeds/:id" element={<div>Cloned Need Page</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Korda hiljutist marsruuti")).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Tartu/)).toBeInTheDocument();
    expect(screen.getByText("4 sõitu")).toBeInTheDocument();
    expect(screen.getByText(/Pärnu → Tallinn/)).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Repeat a recent route")).toBeInTheDocument();
    expect(screen.getByText("4 trips")).toBeInTheDocument();

    const returnButtons = screen.getAllByRole("button", { name: "Post return trip" });
    await user.click(returnButtons[1]);

    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(/Tallinn → Pärnu/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Create listing" }));

    await waitFor(() => {
      expect(cloneNeedSpy).toHaveBeenCalledWith(
        "need-freq-1",
        expect.objectContaining({ reverseRoute: true, copyStopLocations: false }),
        "jwt-1"
      );
    });
    expect(await screen.findByText("Cloned Need Page")).toBeInTheDocument();
  });

  it("renders 'Rode together Nx before' trust badge in PublicProfile, AdDetailView, and MatchCard in EN and ET", async () => {
    const profile: PublicUserProfileModel = {
      id: "driver-42",
      firstName: "Marten",
      memberSince: "2025-01-01T00:00:00Z",
      emailConfirmed: true,
      completedRidesCount: 5,
      priorCompletedRidesWithViewer: 3,
      driverCompletedRidesCount: 5,
      passengerCompletedRidesCount: 0,
      acceptedCancellationCount: 0,
      lateCancellationCount: 0,
      noShowCount: 0,
      reviewCount: 2,
      driverReviewCount: 2,
      passengerReviewCount: 0,
      averageRating: 4.9,
      driverAverageRating: 4.9,
      recentReviews: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 0,
        totalPages: 0,
        hasMore: false,
      },
    };
    vi.spyOn(UserService, "getPublicProfile").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: profile,
    });

    const { unmount: unmountProfile } = render(
      <MemoryRouter initialEntries={["/users/driver-42"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/users/:id" element={<PublicProfile />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Koos sõitnud 3x varem")).toBeInTheDocument();
    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Rode together 3x before")).toBeInTheDocument();
    unmountProfile();

    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });

    const offer: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-badge-1",
      userId: "driver-42",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 2,
      contactUnlocked: false,
      availableSeatCount: 3,
      remainingSeatCount: 2,
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      price: 15,
      isAd: true,
      startAt: "2099-05-11T10:30:00Z",
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      startLocation: { id: "l1", country: "Estonia", city: "Tallinn", address: null },
      destinationLocation: { id: "l2", country: "Estonia", city: "Tartu", address: null },
      poster: {
        firstName: "Marten",
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 2,
        driverReviewCount: 2,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 5,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
    };
    const match: TransportMatchModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-badge-1",
      transportNeedId: "n-1",
      transportOfferId: "offer-badge-1",
      submitterUserId: "pax-99",
      status: "Submitted",
      createdAt: "2026-12-01T10:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 15,
      priorCompletedRidesWithViewer: 4,
      contactUnlocked: false,
      canDecide: true,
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
      submitter: {
        firstName: "Liis",
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 1,
        driverReviewCount: 0,
        passengerReviewCount: 1,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 4,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
    };

    render(
      <MemoryRouter>
        <AdDetailView
          ad={offer}
          type="offer"
          count={3}
          isExpired={false}
          jwt="jwt-1"
          deleting={false}
          reportSuccess={false}
          blockSuccess={false}
          onStartEdit={vi.fn()}
          onRequestDelete={vi.fn()}
          onOpenReport={vi.fn()}
          onOpenBlock={vi.fn()}
          onDismissReportSuccess={vi.fn()}
          onDismissBlockSuccess={vi.fn()}
        />
        <MatchCard
          match={match}
          isNeed={false}
          isBusy={false}
          onOpenChat={vi.fn()}
          onDecision={vi.fn()}
          onRequestCancel={vi.fn()}
        />
      </MemoryRouter>
    );

    expect(screen.getByText("Rode together 2x before")).toBeInTheDocument();
    expect(screen.getByText("Rode together 4x before")).toBeInTheDocument();
  });

  it("MySchedule exposes Ride again and Post return trip on completed past rides", async () => {
    await act(async () => {
      await setAppLanguage("en");
    });
    const user = userEvent.setup();
    vi.spyOn(TransportService, "getFrequentRoutes").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    vi.spyOn(TransportService, "getScheduleNeedsActionCount").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 0 },
    });
    const completedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-comp-1",
      targetAdId: "offer-comp-1",
      transportNeedId: "need-comp-1",
      transportOfferId: "offer-comp-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Completed",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-01T09:00:00Z",
      price: 14,
      seatCount: 1,
      counterpartUserId: "drv-1",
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
    const cloneNeedSpy = vi.spyOn(TransportService, "cloneNeed").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "new-need-1",
        userId: "u-1",
        personCount: 1,
        price: 14,
        isAd: true,
        startAt: "2027-01-10T08:00:00Z",
        createdAt: "2026-12-15T10:00:00Z",
        isOwner: true,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: true,
        activeMatchCount: 0,
      },
    });

    render(
      <MemoryRouter initialEntries={["/my-schedule?tab=past"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Kati", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/my-schedule" element={<MySchedule />} />
            <Route path="/transportneeds/:id" element={<div>Cloned Need Detail</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const rideAgainButtons = await screen.findAllByRole("button", { name: "Ride again" });
    expect(rideAgainButtons.length).toBeGreaterThan(0);
    await user.click(rideAgainButtons[0]);

    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText(/Tallinn → Tartu/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Create listing" }));

    await waitFor(() => {
      expect(cloneNeedSpy).toHaveBeenCalledWith(
        "need-comp-1",
        expect.objectContaining({ reverseRoute: false }),
        "jwt-1"
      );
    });
    expect(await screen.findByText("Cloned Need Detail")).toBeInTheDocument();
  });
});
