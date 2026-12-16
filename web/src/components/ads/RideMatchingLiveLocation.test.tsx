import { act, render, screen, waitFor, within } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { RideLocationUpdatedEvent, TransportMatchModel } from "../../api/types";
import type { MatchStatusChangedEvent } from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";
import RideMatchingSection from "./RideMatchingSection";

const paged = <T,>(items: T[]) => ({
  items,
  page: 1,
  pageSize: 50,
  totalCount: items.length,
  totalPages: items.length > 0 ? 1 : 0,
  hasMore: false,
});

const mockRealtime = vi.hoisted(() => {
  const matchListeners = new Set<(e: MatchStatusChangedEvent) => void>();
  const locationListeners = new Set<(e: RideLocationUpdatedEvent) => void>();

  return {
    emitMatchStatus: (e: MatchStatusChangedEvent) => {
      for (const l of matchListeners) l(e);
    },
    emitRideLocation: (e: RideLocationUpdatedEvent) => {
      for (const l of locationListeners) l(e);
    },
    reset: () => {
      matchListeners.clear();
      locationListeners.clear();
    },
    service: {
      getStatus: () => "connected" as const,
      onStatusChange: vi.fn((cb: (s: "connected") => void) => {
        cb("connected");
        return () => {};
      }),
      onReconnected: vi.fn(() => () => {}),
      subscribeMatchStatusChanged: vi.fn(
        (_jwt: string, cb: (e: MatchStatusChangedEvent) => void) => {
          matchListeners.add(cb);
          return () => matchListeners.delete(cb);
        }
      ),
      subscribeRideCheckInUpdated: vi.fn(() => () => {}),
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
  RealtimeService: mockRealtime.service,
}));

const baseAcceptedMatch: TransportMatchModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "match-live-1",
  transportNeedId: "need-1",
  transportOfferId: "offer-live-1",
  submitterUserId: "user-2",
  status: "Accepted",
  createdAt: "2026-12-01T00:00:00Z",
  personCount: 1,
  availableSeatCount: 3,
  price: 14,
  description: null,
  priorCompletedRidesWithViewer: 0,
  submitter: {
    firstName: "Kati",
    lastName: "Kask",
    email: "kati@rideshare.ee",
    phoneNumber: "+372 5555 5555",
    contactUnlocked: true,
    emailConfirmed: true,
    reviewCount: 0,
    driverReviewCount: 0,
    passengerReviewCount: 0,
    driverCompletedRidesCount: 0,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
    spokenLanguages: [],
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
  liveLocation: null,
};

describe("RideMatchingSection live driver location", () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    mockRealtime.reset();
  });

  it("renders LiveDriverMap on ActiveUserMatchCard for Accepted match and updates/clears via SignalR RideLocationUpdated", async () => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([baseAcceptedMatch]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-live-1"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Tamm"
          isOwner={false}
          defaultCount={3}
          defaultPrice={14}
          startLocation={{
            id: "loc-start-1",
            country: "Estonia",
            city: "Tallinn",
            latitude: 59.437,
            longitude: 24.7536,
          }}
          destinationLocation={{
            id: "loc-dest-1",
            country: "Estonia",
            city: "Tartu",
            latitude: 58.378,
            longitude: 26.729,
          }}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await screen.findByText(/Sinu esitatud soov/i);
    expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();

    // Unrelated offer event is ignored
    act(() => {
      mockRealtime.emitRideLocation({
        transportOfferId: "offer-other",
        isActive: true,
        latitude: 59.437,
        longitude: 24.7536,
        heading: 90,
        updatedAtUtc: "2026-12-16T12:00:00Z",
        expiresAtUtc: "2099-12-16T12:15:00Z",
      });
    });
    expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();

    // Active live location event for this offer renders LiveDriverMap with driver label
    act(() => {
      mockRealtime.emitRideLocation({
        transportOfferId: "offer-live-1",
        isActive: true,
        latitude: 59.41,
        longitude: 24.79,
        heading: 185,
        updatedAtUtc: "2026-12-16T12:01:00Z",
        expiresAtUtc: "2099-12-16T12:16:00Z",
      });
    });

    const liveMap = await screen.findByTestId("live-driver-map");
    expect(liveMap).toBeInTheDocument();
    expect(within(liveMap).getByText(/Jaan Tamm/)).toBeInTheDocument();

    // Stop event (isActive: false) hides LiveDriverMap immediately
    act(() => {
      mockRealtime.emitRideLocation({
        transportOfferId: "offer-live-1",
        isActive: false,
        latitude: null,
        longitude: null,
        heading: null,
        updatedAtUtc: "2026-12-16T12:05:00Z",
        expiresAtUtc: null,
      });
    });

    await waitFor(() => {
      expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();
    });
  });

  it("clears LiveDriverMap when match status leaves Accepted via SignalR MatchStatusChanged", async () => {
    const getForOfferSpy = vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          ...baseAcceptedMatch,
          id: "match-live-2",
          transportOfferId: "offer-live-2",
          liveLocation: {
            latitude: 59.41,
            longitude: 24.79,
            heading: 120,
            updatedAtUtc: "2026-12-16T12:00:00Z",
            expiresAtUtc: "2099-12-16T12:15:00Z",
          },
        },
      ]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="offer"
          adId="offer-live-2"
          adOwnerUserId="driver-1"
          adOwnerName="Jaan Tamm"
          isOwner={false}
          defaultCount={3}
          defaultPrice={14}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    expect(await screen.findByTestId("live-driver-map")).toBeInTheDocument();

    getForOfferSpy.mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          ...baseAcceptedMatch,
          id: "match-live-2",
          transportOfferId: "offer-live-2",
          status: "Completed",
          liveLocation: null,
        },
      ]),
    });

    act(() => {
      mockRealtime.emitMatchStatus({
        transportId: "match-live-2",
        transportNeedId: "need-1",
        transportOfferId: "offer-live-2",
        status: "Completed",
        occurredAtUtc: "2026-12-16T12:10:00Z",
      });
    });

    await waitFor(() => {
      expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();
    });
  });

  it("renders LiveDriverMap for passenger owning a Need ad when driver shares live location", async () => {
    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: paged([
        {
          ...baseAcceptedMatch,
          id: "match-need-live-1",
          transportNeedId: "need-live-1",
          transportOfferId: "offer-counter-1",
          liveLocation: null,
        },
      ]),
    });

    render(
      <MemoryRouter>
        <RideMatchingSection
          type="need"
          adId="need-live-1"
          isOwner={true}
          defaultCount={1}
          defaultPrice={12}
          jwt="jwt-passenger"
        />
      </MemoryRouter>
    );

    await screen.findByText(/Kati Kask/i);
    expect(screen.queryByTestId("live-driver-map")).not.toBeInTheDocument();

    act(() => {
      mockRealtime.emitRideLocation({
        transportOfferId: "offer-counter-1",
        isActive: true,
        latitude: 58.378,
        longitude: 26.729,
        heading: 45,
        updatedAtUtc: "2026-12-16T12:00:00Z",
        expiresAtUtc: "2099-12-16T12:15:00Z",
      });
    });

    expect(await screen.findByTestId("live-driver-map")).toBeInTheDocument();
  });
});
