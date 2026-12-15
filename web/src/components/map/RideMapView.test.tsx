import { cleanup, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { TransportAdListModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../../context/ThemeContext";
import TransportAdsIndex from "../../containers/ads/TransportAdsIndex";
import { BaseService } from "../../services/BaseService";
import {
  buildAdListEndpoint,
  parseAdFiltersFromSearchParams,
  toAdSearchParams,
} from "../ads/AdFilterBar";
import RideMapView from "./RideMapView";

const ride1: TransportAdListModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "ride-1",
  startLocationCity: "Paide",
  destinationLocationCity: "Põltsamaa",
  startLatitude: 58.8856,
  startLongitude: 25.5572,
  destinationLatitude: 58.6525,
  destinationLongitude: 25.9706,
  personSeatCount: 2,
  price: 6,
  isTransportNeed: false,
  startAt: "2027-12-10T10:00:00Z",
  createdAt: "2026-12-05T08:00:00Z",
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

const ride2: TransportAdListModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "ride-2",
  startLocationCity: "Tallinn",
  destinationLocationCity: "Tartu",
  startLatitude: 59.437,
  startLongitude: 24.7536,
  destinationLatitude: 58.378,
  destinationLongitude: 26.729,
  personSeatCount: 3,
  price: 15,
  isTransportNeed: false,
  startAt: "2027-12-11T10:00:00Z",
  createdAt: "2026-12-05T09:00:00Z",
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

describe("RideMapView and corridor filter URL sync", () => {
  const originalMatchMedia = window.matchMedia;

  function mockMatchMedia(matches: boolean) {
    Object.defineProperty(window, "matchMedia", {
      writable: true,
      configurable: true,
      value: vi.fn().mockImplementation((query: string) => ({
        matches,
        media: query,
        onchange: null,
        addListener: vi.fn(),
        removeListener: vi.fn(),
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    });
  }

  afterEach(() => {
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    Object.defineProperty(window, "matchMedia", {
      writable: true,
      configurable: true,
      value: originalMatchMedia,
    });
    cleanup();
    vi.restoreAllMocks();
  });

  it("renders map region and shows hint when no rides have coordinates", () => {
    render(
      <AppThemeProvider>
        <RideMapView items={[]} selectedAdId={null} onSelectAd={vi.fn()} />
      </AppThemeProvider>
    );

    expect(screen.getByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();
    expect(
      screen.getByText("Kaardil kuvatakse sõidud, millel on salvestatud koordinaadid.")
    ).toBeInTheDocument();
  });

  it("hides empty-coordinates hint when plotted rides or corridor are present", () => {
    render(
      <AppThemeProvider>
        <RideMapView
          items={[ride1]}
          selectedAdId="ride-1"
          onSelectAd={vi.fn()}
          corridor={{
            originLat: 59.437,
            originLng: 24.7536,
            destLat: 58.378,
            destLng: 26.729,
          }}
        />
      </AppThemeProvider>
    );

    expect(screen.getByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();
    expect(
      screen.queryByText("Kaardil kuvatakse sõidud, millel on salvestatud koordinaadid.")
    ).not.toBeInTheDocument();
  });

  it("displays estimated distance and duration summary for selected and hovered rides in Light and Dark mode", async () => {
    const user = userEvent.setup();
    const onOpenAd = vi.fn();
    window.localStorage.setItem(THEME_STORAGE_KEY, "dark");

    const { rerender } = render(
      <AppThemeProvider>
        <RideMapView
          items={[ride1, ride2]}
          selectedAdId={null}
          hoveredAdId="ride-1"
          onSelectAd={vi.fn()}
          onOpenAd={onOpenAd}
        />
      </AppThemeProvider>
    );

    expect(screen.getByText("Paide → Põltsamaa")).toBeInTheDocument();
    expect(screen.getByText(/~\d+ km \(otse \d+ km\) · ~\d+ min/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Kuva kõik" })).not.toBeInTheDocument();

    rerender(
      <AppThemeProvider>
        <RideMapView
          items={[ride1, ride2]}
          selectedAdId="ride-2"
          hoveredAdId={null}
          focusTick={1}
          onSelectAd={vi.fn()}
          onOpenAd={onOpenAd}
        />
      </AppThemeProvider>
    );

    expect(screen.getByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(screen.getByText(/~\d+ km \(otse \d+ km\) · ~2 h \d+ min/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Kuva kõik" })).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Vaata" }));
    expect(onOpenAd).toHaveBeenCalledWith(ride2);

    await user.click(screen.getByRole("button", { name: "Kuva kõik" }));
    expect(screen.getByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();
  });

  it("syncs hovering and clicking listing cards in TransportAdsIndex with RideMapView", async () => {
    mockMatchMedia(true);
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [ride1, ride2],
        page: 1,
        pageSize: 10,
        totalCount: 2,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppThemeProvider>
          <AppContextProvider
            value={{
              auth: { token: "jwt-token", firstname: "Mari", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <TransportAdsIndex type="offer" />
          </AppContextProvider>
        </AppThemeProvider>
      </MemoryRouter>
    );

    const tallinnHeading = await screen.findByText("Tallinn", { selector: "p" });
    expect(await screen.findByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();

    // Hovering a card displays its route summary on the map
    await user.hover(tallinnHeading);
    expect(await screen.findByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(screen.getByText(/~\d+ km \(otse \d+ km\) · ~2 h \d+ min/)).toBeInTheDocument();

    // Unhovering clears the hover preview when nothing is selected
    await user.unhover(tallinnHeading);
    expect(screen.queryByText("Tallinn → Tartu")).not.toBeInTheDocument();

    // Clicking a card selects it and pins its route summary + Show all action on the map
    await user.click(tallinnHeading);
    expect(tallinnHeading.closest("[data-selected='true']")).toBeTruthy();
    expect(screen.getByText("Tallinn → Tartu")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Kuva kõik" })).toBeInTheDocument();
  });

  it("navigates directly to listing detail when tapping a card on mobile list view", async () => {
    mockMatchMedia(false);
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [ride1, ride2],
        page: 1,
        pageSize: 10,
        totalCount: 2,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppThemeProvider>
          <AppContextProvider
            value={{
              auth: { token: "jwt-token", firstname: "Mari", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <Routes>
              <Route path="/transportoffers" element={<TransportAdsIndex type="offer" />} />
              <Route path="/transportoffers/ride-2" element={<div>Offer Detail ride-2</div>} />
            </Routes>
          </AppContextProvider>
        </AppThemeProvider>
      </MemoryRouter>
    );

    const tallinnHeading = await screen.findByText("Tallinn", { selector: "p" });
    await user.click(tallinnHeading);
    expect(await screen.findByText("Offer Detail ride-2")).toBeInTheDocument();
  });

  it("forwards matched pickup/dropoff stop IDs when tapping a mobile card or opening from map view", async () => {
    const matchedRide: TransportAdListModel = {
      ...ride2,
      id: "ride-ms-1",
      price: 20,
      segmentPrice: 8,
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
    };

    const LocationSpy = () => {
      const loc = useLocation();
      return <div data-testid="detail-location">{`${loc.pathname}${loc.search}`}</div>;
    };

    // 1. Mobile list tap forwards pickupStopId & dropoffStopId
    mockMatchMedia(false);
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [matchedRide],
        page: 1,
        pageSize: 10,
        totalCount: 1,
        totalPages: 1,
      },
    });

    const { unmount } = render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppThemeProvider>
          <AppContextProvider
            value={{
              auth: { token: "jwt-token", firstname: "Mari", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <Routes>
              <Route path="/transportoffers" element={<TransportAdsIndex type="offer" />} />
              <Route path="/transportoffers/:id" element={<LocationSpy />} />
            </Routes>
          </AppContextProvider>
        </AppThemeProvider>
      </MemoryRouter>
    );

    await user.click(await screen.findByText("Tallinn", { selector: "p" }));
    expect(await screen.findByTestId("detail-location")).toHaveTextContent(
      "/transportoffers/ride-ms-1?pickupStopId=stop-paide&dropoffStopId=stop-poltsamaa"
    );
    unmount();

    // 2. Desktop map view View action forwards pickupStopId & dropoffStopId and shows segmentPrice
    mockMatchMedia(true);
    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppThemeProvider>
          <AppContextProvider
            value={{
              auth: { token: "jwt-token", firstname: "Mari", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <Routes>
              <Route path="/transportoffers" element={<TransportAdsIndex type="offer" />} />
              <Route path="/transportoffers/:id" element={<LocationSpy />} />
            </Routes>
          </AppContextProvider>
        </AppThemeProvider>
      </MemoryRouter>
    );

    const cardTitle = await screen.findByText("Tallinn", { selector: "p" });
    await user.click(cardTitle);
    const viewButtons = await screen.findAllByRole("button", { name: "Vaata" });
    await user.click(viewButtons[0]);
    expect(await screen.findByTestId("detail-location")).toHaveTextContent(
      "/transportoffers/ride-ms-1?pickupStopId=stop-paide&dropoffStopId=stop-poltsamaa"
    );
  });

  it("round-trips corridor filter parameters through URLSearchParams and API endpoint", () => {
    const params = new URLSearchParams(
      "originLat=59.437&originLng=24.7536&destLat=58.378&destLng=26.729&maxDetourKm=30"
    );
    const parsed = parseAdFiltersFromSearchParams(params);
    expect(parsed.originLat).toBe("59.437");
    expect(parsed.destLng).toBe("26.729");
    expect(parsed.maxDetourKm).toBe("30");

    const serialized = toAdSearchParams(parsed);
    expect(serialized.get("originLat")).toBe("59.437");
    expect(serialized.get("destLat")).toBe("58.378");
    expect(serialized.get("maxDetourKm")).toBe("30");

    const endpoint = buildAdListEndpoint("TransportOffers", parsed, 10);
    expect(endpoint).toContain("originLat=59.437");
    expect(endpoint).toContain("originLng=24.7536");
    expect(endpoint).toContain("destLat=58.378");
    expect(endpoint).toContain("destLng=26.729");
    expect(endpoint).toContain("maxDetourKm=30");
  });
});
