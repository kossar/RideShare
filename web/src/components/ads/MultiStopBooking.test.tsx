import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { describe, expect, it, vi } from "vitest";
import type {
  ScheduleItemModel,
  TransportAdListModel,
  TransportMatchModel,
  TransportOfferModel,
} from "../../api/types";
import MySchedule from "../../containers/schedule/MySchedule";
import { AppContextProvider } from "../../context/AppContext";
import {
  buildAdDetailPath,
  computeEstimatedPickupIso,
  computeSegmentUnitPrice,
  getSegmentRemainingSeats,
  resolveInitialSegmentStopIds,
} from "../../helpers/multiStopHelpers";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import CardContainer from "../card/CardContainer";
import AdDetailView from "./AdDetailView";
import { ActiveUserMatchCard, MatchCard } from "./MatchCard";
import RequestForOfferForm from "./RequestForOfferForm";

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

const sampleStops = [
  {
    id: "stop-paide",
    orderIndex: 0,
    city: "Paide",
    address: "Keskväljak 5",
    latitude: 58.8856,
    longitude: 25.5572,
    estimatedOffsetMinutes: 60,
    priceFromStart: 7,
  },
  {
    id: "stop-poltsamaa",
    orderIndex: 1,
    city: "Põltsamaa",
    address: "Kesk 3",
    latitude: 58.6525,
    longitude: 25.9706,
    estimatedOffsetMinutes: 90,
    priceFromStart: null,
  },
];

describe("Multi-stop helpers, booking form, timeline, manifest, cards, and schedule", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("computes segment price, ETA, and leg remaining seats accurately", () => {
    const start = { latitude: 59.437, longitude: 24.7536 };
    const dest = { latitude: 58.378, longitude: 26.729 };

    // Origin -> Paide uses explicit 7 €, Paide -> Dest = 13 €
    expect(computeSegmentUnitPrice(20, start, sampleStops, dest, 0, 1)).toBe(7);
    expect(computeSegmentUnitPrice(20, start, sampleStops, dest, 1, 3)).toBe(13);
    // Paide -> Põltsamaa prorates between Paide (7 €) and Tartu (20 €)
    const paideToPoltsamaa = computeSegmentUnitPrice(20, start, sampleStops, dest, 1, 2);
    expect(paideToPoltsamaa).toBeGreaterThan(0);
    expect(paideToPoltsamaa).toBeLessThan(13);

    expect(computeEstimatedPickupIso("2026-12-20T10:00:00.000Z", sampleStops, 0)).toBe(
      "2026-12-20T10:00:00.000Z"
    );
    expect(computeEstimatedPickupIso("2026-12-20T10:00:00.000Z", sampleStops, 1)).toBe(
      "2026-12-20T11:00:00.000Z"
    );

    expect(getSegmentRemainingSeats([0, 2, 1], 1, 2, 2)).toBe(2);
    expect(getSegmentRemainingSeats([0, 2, 1], 1, 3, 2)).toBe(1);
    expect(getSegmentRemainingSeats([0, 2, 1], 0, 2, 2)).toBe(0);
  });

  it("renders stop selector with live ETA, segment fare, and leg seat gating in RequestForOfferForm", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn().mockResolvedValue(undefined);

    render(
      <RequestForOfferForm
        defaultCount={2}
        defaultPrice={20}
        startCity="Tallinn"
        destinationCity="Tartu"
        startLat={59.437}
        startLng={24.7536}
        destLat={58.378}
        destLng={26.729}
        startAt="2026-12-20T10:00:00Z"
        stopLocations={sampleStops}
        legRemainingSeatCounts={[0, 2, 2]}
        onSubmit={onSubmit}
        onCancel={vi.fn()}
      />
    );

    // Initially Origin -> Destination: leg 0 has 0 seats -> warning shown and submit disabled
    expect(screen.getByText(/Valitud lõigul pole vabu kohti/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Saada soov/i })).toBeDisabled();

    // Pick Paide as boarding stop
    await user.click(screen.getByLabelText(/Pealetuleku peatus/i));
    await user.click(await screen.findByRole("option", { name: /Paide/i }));

    // Segment Paide -> Tartu has 2/2 seats and 13 € fare
    expect(screen.queryByText(/Valitud lõigul pole vabu kohti/i)).not.toBeInTheDocument();
    expect(screen.getByText(/Sel lõigul on 2 \/ 2 kohta vaba/i)).toBeInTheDocument();
    expect(screen.getByText(/13 € \/ koht/i)).toBeInTheDocument();

    const submitBtn = screen.getByRole("button", { name: /Saada soov/i });
    expect(submitBtn).toBeEnabled();
    await user.click(submitBtn);

    await waitFor(() => {
      expect(onSubmit).toHaveBeenCalledWith(
        expect.objectContaining({
          personCount: 1,
          price: 13,
          pickupStopId: "stop-paide",
          dropoffStopId: undefined,
        })
      );
    });
  });

  it("enforces live segmentMaxSeats in resolver and shows offer availableSeatCount as total", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn().mockResolvedValue(undefined);

    render(
      <RequestForOfferForm
        defaultCount={3}
        totalSeats={4}
        defaultPrice={20}
        startCity="Tallinn"
        destinationCity="Tartu"
        startLat={59.437}
        startLng={24.7536}
        destLat={58.378}
        destLng={26.729}
        startAt="2026-12-20T10:00:00Z"
        stopLocations={sampleStops}
        legRemainingSeatCounts={[1, 3, 2]}
        onSubmit={onSubmit}
        onCancel={vi.fn()}
      />
    );

    // Initially Origin -> Destination: min(1, 3, 2) = 1 seat remaining out of 4 total capacity
    expect(screen.getByText(/Sel lõigul on 1 \/ 4 kohta vaba/i)).toBeInTheDocument();

    // Entering 2 seats (> segmentMaxSeats=1, even though <= defaultCount=3) must fail live Zod validation
    const seatInput = screen.getByLabelText(/Inimeste arv/i);
    await user.clear(seatInput);
    await user.type(seatInput, "2");
    await user.click(screen.getByRole("button", { name: /Saada soov/i }));

    expect(await screen.findByText(/Maksimaalselt 1 kohta/i)).toBeInTheDocument();
    expect(onSubmit).not.toHaveBeenCalled();

    // Switching pickup stop to Paide frees 2 seats (min(3, 2) = 2), clearing error and enabling submit
    await user.click(screen.getByLabelText(/Pealetuleku peatus/i));
    await user.click(await screen.findByRole("option", { name: /Paide/i }));

    expect(screen.getByText(/Sel lõigul on 2 \/ 4 kohta vaba/i)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByText(/Maksimaalselt 1 kohta/i)).not.toBeInTheDocument();
    });

    await user.click(screen.getByRole("button", { name: /Saada soov/i }));
    await waitFor(() => {
      expect(onSubmit).toHaveBeenCalledWith(
        expect.objectContaining({
          personCount: 2,
          pickupStopId: "stop-paide",
        })
      );
    });
  });

  it("wires offer availableSeatCount as totalSeats through RideMatchingSection into RequestForOfferForm", async () => {
    const user = userEvent.setup();
    const offer: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-cap-1",
      userId: "driver-1",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: true,
      remainingSeatCount: 1,
      legRemainingSeatCounts: [1, 3, 2],
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      availableSeatCount: 4,
      price: 20,
      isAd: true,
      startAt: "2026-12-20T10:00:00Z",
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      startLocation: {
        id: "loc-start-1",
        country: "Estonia",
        city: "Tallinn",
        address: "Viru 1",
        latitude: 59.437,
        longitude: 24.7536,
      },
      destinationLocation: {
        id: "loc-dest-1",
        country: "Estonia",
        city: "Tartu",
        address: "Raekoja 1",
        latitude: 58.378,
        longitude: 26.729,
      },
      stopLocations: sampleStops,
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: "111AAA" },
      poster: {
        firstName: "Jaan",
        lastName: "Tamm",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
    };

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

    render(
      <MemoryRouter>
        <AdDetailView
          ad={offer}
          type="offer"
          count={4}
          isExpired={false}
          jwt="jwt-passenger"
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
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    expect(screen.getByText(/Sel lõigul on 1 \/ 4 kohta vaba/i)).toBeInTheDocument();
  });

  it("renders interactive timeline for passengers and stop-by-stop manifest for drivers on AdDetailView", async () => {
    const user = userEvent.setup();
    const offer: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-ms-1",
      userId: "driver-1",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: true,
      remainingSeatCount: 0,
      legRemainingSeatCounts: [0, 2, 2],
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      availableSeatCount: 2,
      price: 20,
      isAd: true,
      startAt: "2026-12-20T10:00:00Z",
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      startLocation: {
        id: "loc-start-1",
        country: "Estonia",
        city: "Tallinn",
        address: "Viru 1",
        latitude: 59.437,
        longitude: 24.7536,
      },
      destinationLocation: {
        id: "loc-dest-1",
        country: "Estonia",
        city: "Tartu",
        address: "Raekoja 1",
        latitude: 58.378,
        longitude: 26.729,
      },
      stopLocations: sampleStops,
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: "111AAA" },
      poster: {
        firstName: "Jaan",
        lastName: "Tamm",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
    };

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

    const { unmount } = render(
      <MemoryRouter>
        <AdDetailView
          ad={offer}
          type="offer"
          count={2}
          isExpired={false}
          jwt="jwt-passenger"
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
      </MemoryRouter>
    );

    expect(await screen.findByText(/Marsruut ja vahepeatused/i)).toBeInTheDocument();
    expect(screen.getByText(/Järgmisel lõigul 0 \/ 2 kohta vaba/i)).toBeInTheDocument();

    // Clicking "Peale siit" on Paide opens RequestForOfferForm pre-selected to Paide
    const boardButtons = screen.getAllByRole("button", { name: /^Peale siit$/i });
    await user.click(boardButtons[1]);
    expect(await screen.findByText(/^13 € \/ koht$/i)).toBeInTheDocument();
    expect(screen.getByText(/Kuulutuse hind: 13 € \/ koht/i)).toBeInTheDocument();
    unmount();

    // Driver view renders Stop-by-stop passenger manifest
    const driverMatch: TransportMatchModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-ms-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-ms-1",
      submitterUserId: "pass-1",
      status: "Accepted",
      createdAt: "2026-12-01T12:00:00Z",
      personCount: 2,
      availableSeatCount: 2,
      price: 7,
      priorCompletedRidesWithViewer: 0,
      segmentPrice: 7,
      legRemainingSeatCount: 0,
      estimatedPickupAt: "2026-12-20T10:00:00Z",
      matchedPickupStop: {
        orderIndex: -1,
        city: "Tallinn",
        address: "Viru 1",
        isRouteOrigin: true,
        isRouteDestination: false,
      },
      matchedDropoffStop: {
        stopId: "stop-paide",
        orderIndex: 0,
        city: "Paide",
        address: "Keskväljak 5",
        estimatedOffsetMinutes: 60,
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      submitter: {
        firstName: "Mari",
        lastName: "Mets",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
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
      unreadMessageCount: 0,
      instantBookFallback: false,
    };

    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [driverMatch],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });

    render(
      <MemoryRouter>
        <AdDetailView
          ad={{ ...offer, isOwner: true }}
          type="offer"
          count={2}
          isExpired={false}
          jwt="jwt-driver"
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
      </MemoryRouter>
    );

    expect(await screen.findByText(/Peatuste reisijate nimekiri/i)).toBeInTheDocument();
    expect(screen.getByText(/\+2 peale: Mari Mets \(2\)/i)).toBeInTheDocument();
    expect(screen.getByText(/-2 maha: Mari Mets \(2\)/i)).toBeInTheDocument();
    expect(screen.getByText(/2 \/ 2 kohta hõivatud/i)).toBeInTheDocument();
  });

  it("renders matched segment metadata on CardContainer, MatchCard, ActiveUserMatchCard, and MySchedule", async () => {
    const adItem: TransportAdListModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-list-1",
      startLocationCity: "Tallinn",
      destinationLocationCity: "Tartu",
      personSeatCount: 3,
      remainingSeatCount: 0,
      legRemainingSeatCount: 2,
      price: 20,
      segmentPrice: 13,
      estimatedPickupAt: "2026-12-20T11:00:00Z",
      matchedPickupStop: {
        stopId: "stop-paide",
        orderIndex: 0,
        city: "Paide",
        estimatedOffsetMinutes: 60,
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      matchedDropoffStop: {
        orderIndex: 1,
        city: "Tartu",
        isRouteOrigin: false,
        isRouteDestination: true,
      },
      isTransportNeed: false,
      startAt: "2026-12-20T10:00:00Z",
      createdAt: "2026-12-01T10:00:00Z",
      userCanView: true,
      posterEmailConfirmed: true,
      posterReviewCount: 0,
      driverReviewCount: 0,
      passengerReviewCount: 0,
      driverCompletedRidesCount: 0,
      passengerCompletedRidesCount: 0,
      acceptedCancellationCount: 0,
      lateCancellationCount: 0,
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      pendingRequestCount: 0,
      unreadMessageCount: 0,
    };

    const matchItem: TransportMatchModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "match-card-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-list-1",
      submitterUserId: "u-1",
      status: "Submitted",
      createdAt: "2026-12-01T10:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 13,
      segmentPrice: 13,
      legRemainingSeatCount: 2,
      priorCompletedRidesWithViewer: 0,
      estimatedPickupAt: "2026-12-20T11:00:00Z",
      matchedPickupStop: {
        stopId: "stop-paide",
        orderIndex: 0,
        city: "Paide",
        estimatedOffsetMinutes: 60,
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      matchedDropoffStop: {
        orderIndex: 1,
        city: "Tartu",
        isRouteOrigin: false,
        isRouteDestination: true,
      },
      contactUnlocked: false,
      canDecide: true,
      canCancel: true,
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
    };

    const schedItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "sched-1",
      targetAdId: "offer-list-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Accepted",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "Raekoja 1",
      startAt: "2026-12-20T10:00:00Z",
      estimatedPickupAt: "2026-12-20T11:00:00Z",
      matchedPickupStop: {
        stopId: "stop-paide",
        orderIndex: 0,
        city: "Paide",
        address: "Keskväljak 5",
        estimatedOffsetMinutes: 60,
        isRouteOrigin: false,
        isRouteDestination: false,
      },
      matchedDropoffStop: {
        orderIndex: 1,
        city: "Tartu",
        address: "Raekoja 1",
        isRouteOrigin: false,
        isRouteDestination: true,
      },
      price: 13,
      seatCount: 1,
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
      data: { items: [schedItem], page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Mets" },
            setState: vi.fn(),
          }}
        >
          <CardContainer transportAd={adItem} />
          <MatchCard
            match={matchItem}
            isNeed={false}
            isBusy={false}
            onOpenChat={vi.fn()}
            onDecision={vi.fn()}
            onRequestCancel={vi.fn()}
          />
          <ActiveUserMatchCard
            match={matchItem}
            isNeed={false}
            isBusy={false}
            onOpenChat={vi.fn()}
            onRequestCancel={vi.fn()}
          />
          <MySchedule />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(screen.getByText(/Sobiv lõik: Paide → Tartu/i)).toBeInTheDocument();
    expect(screen.getByText(/Kogu marsruut: 20 €/i)).toBeInTheDocument();
    expect(screen.getByText(/2 \/ 3 kohta sel lõigul/i)).toBeInTheDocument();
    expect(screen.getAllByText(/Paide → Tartu/i).length).toBeGreaterThanOrEqual(2);
    expect(screen.getByText(/Kohti sel lõigul:/i)).toBeInTheDocument();
    expect(
      await screen.findAllByText(/Sinu lõik: Keskväljak 5, Paide → Raekoja 1, Tartu/i)
    ).not.toHaveLength(0);

    const viewLinks = screen.getAllByRole("link", { name: /Vaata/i });
    expect(viewLinks[0]).toHaveAttribute(
      "href",
      "/transportoffers/offer-list-1?pickupStopId=stop-paide"
    );
  });

  it("builds deep-link paths with intermediate stop IDs only and validates URL query parameters", () => {
    expect(
      buildAdDetailPath({
        id: "offer-1",
        isTransportNeed: false,
        matchedPickupStop: {
          stopId: "stop-paide",
          orderIndex: 0,
          city: "Paide",
          isRouteOrigin: false,
          isRouteDestination: false,
        },
        matchedDropoffStop: {
          stopId: "stop-poltsamaa",
          orderIndex: 1,
          city: "Põltsamaa",
          isRouteOrigin: false,
          isRouteDestination: false,
        },
      })
    ).toBe("/transportoffers/offer-1?pickupStopId=stop-paide&dropoffStopId=stop-poltsamaa");

    expect(
      buildAdDetailPath({
        id: "offer-2",
        isTransportNeed: false,
        matchedPickupStop: {
          stopId: null,
          orderIndex: -1,
          city: "Tallinn",
          isRouteOrigin: true,
          isRouteDestination: false,
        },
        matchedDropoffStop: {
          stopId: null,
          orderIndex: 2,
          city: "Tartu",
          isRouteOrigin: false,
          isRouteDestination: true,
        },
      })
    ).toBe("/transportoffers/offer-2");

    expect(
      buildAdDetailPath({
        id: "need-1",
        isTransportNeed: true,
        matchedPickupStop: {
          stopId: "stop-paide",
          orderIndex: 0,
          city: "Paide",
          isRouteOrigin: false,
          isRouteDestination: false,
        },
        matchedDropoffStop: null,
      })
    ).toBe("/transportneeds/need-1");

    expect(resolveInitialSegmentStopIds("?pickupStopId=stop-paide", sampleStops)).toEqual({
      pickupStopId: "stop-paide",
      dropoffStopId: null,
    });
    expect(
      resolveInitialSegmentStopIds(
        "?pickupStopId=stop-paide&dropoffStopId=stop-poltsamaa",
        sampleStops
      )
    ).toEqual({
      pickupStopId: "stop-paide",
      dropoffStopId: "stop-poltsamaa",
    });
    // Invalid reversed order resets to full route
    expect(
      resolveInitialSegmentStopIds(
        "?pickupStopId=stop-poltsamaa&dropoffStopId=stop-paide",
        sampleStops
      )
    ).toEqual({
      pickupStopId: null,
      dropoffStopId: null,
    });
    // Unknown stop IDs are ignored
    expect(resolveInitialSegmentStopIds("?pickupStopId=unknown-stop", sampleStops)).toEqual({
      pickupStopId: null,
      dropoffStopId: null,
    });
  });

  it("initializes AdDetailView timeline, summary fare/ETA/seats, and RequestForOfferForm from URL query params and ignores invalid params", async () => {
    const user = userEvent.setup();
    const offer: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-deeplink-1",
      userId: "driver-1",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 0,
      contactUnlocked: true,
      remainingSeatCount: 0,
      legRemainingSeatCounts: [0, 2, 2],
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      availableSeatCount: 2,
      price: 20,
      isAd: true,
      startAt: "2026-12-20T10:00:00Z",
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      startLocation: {
        id: "loc-start-1",
        country: "Estonia",
        city: "Tallinn",
        address: "Viru 1",
        latitude: 59.437,
        longitude: 24.7536,
      },
      destinationLocation: {
        id: "loc-dest-1",
        country: "Estonia",
        city: "Tartu",
        address: "Raekoja 1",
        latitude: 58.378,
        longitude: 26.729,
      },
      stopLocations: sampleStops,
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: "111AAA" },
      poster: {
        firstName: "Jaan",
        lastName: "Tamm",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
    };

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

    const { unmount } = render(
      <MemoryRouter initialEntries={["/transportoffers/offer-deeplink-1?pickupStopId=stop-paide"]}>
        <AdDetailView
          ad={offer}
          type="offer"
          count={2}
          isExpired={false}
          jwt="jwt-passenger"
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
      </MemoryRouter>
    );

    // Summary card shows segment fare (13 €), full-route hint (20 €), leg seats (2 / 2), and matched segment label
    expect(await screen.findByText(/^13 € \/ koht$/i)).toBeInTheDocument();
    expect(screen.getByText(/Kogu marsruut: 20 €/i)).toBeInTheDocument();
    expect(screen.getByText(/^2 \/ 2 kohta vaba$/i)).toBeInTheDocument();
    expect(screen.getByText(/Sobiv lõik: Paide → Tartu/i)).toBeInTheDocument();

    // Stop timeline marks Paide as boarding stop and Tartu as drop-off stop
    expect(screen.getByRole("button", { name: /^Pealetuleku peatus$/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Mahamineku peatus$/i })).toBeInTheDocument();

    // RequestForOfferForm initializes directly to Paide -> Tartu and 13 €
    await user.click(await screen.findByRole("button", { name: /^Esita soov$/i }));
    expect(screen.getByText(/Sel lõigul on 2 \/ 2 kohta vaba/i)).toBeInTheDocument();
    expect(screen.getByText(/Kuulutuse hind: 13 € \/ koht × 1 = 13 € kokku/i)).toBeInTheDocument();
    unmount();

    // Invalid stop order falls back to origin-to-destination defaults (20 € / koht and 0 / 2 kohta vaba)
    render(
      <MemoryRouter
        initialEntries={[
          "/transportoffers/offer-deeplink-1?pickupStopId=stop-poltsamaa&dropoffStopId=stop-paide",
        ]}
      >
        <AdDetailView
          ad={offer}
          type="offer"
          count={2}
          isExpired={false}
          jwt="jwt-passenger"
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
      </MemoryRouter>
    );

    expect(await screen.findByText(/^20 € \/ koht$/i)).toBeInTheDocument();
    expect(screen.getByText(/^0 \/ 2 kohta vaba$/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Pealetuleku peatus$/i })).not.toBeInTheDocument();
  });
});
