import { act, cleanup, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../../context/ThemeContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import AdDetail from "./AdDetail";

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

const baseOfferWithCoords: TransportOfferModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "offer-123",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: false,
  priorCompletedRidesWithViewer: 0,
  contactUnlocked: true,
  remainingSeatCount: 3,
  activeMatchCount: 0,
  isOnWaitlist: false,
  waitlistCount: 0,
  poster: {
    firstName: "Jaan",
    lastName: "Tamm",
    email: "jaan@rideshare.ee",
    phoneNumber: "+372 5551 2345",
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
  startLocation: {
    id: "loc-1",
    country: "Estonia",
    city: "Tallinn",
    address: "Viru 1",
    latitude: 59.437,
    longitude: 24.7536,
  },
  destinationLocation: {
    id: "loc-2",
    country: "Estonia",
    city: "Tartu",
    address: "Raekoja 1",
    latitude: 58.378,
    longitude: 26.729,
  },
  vehicle: {
    id: "veh-1",
    make: "Skoda",
    model: "Octavia",
    number: "123ABC",
  },
  availableSeatCount: 3,
  price: 15,
  isAd: true,
  description: "Mugav auto",
  startAt: "2026-12-20T12:00:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  instantBookExcludeRecentNoShows: false,
};

describe("AdDetail route map preview", () => {
  beforeEach(() => {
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
    vi.spyOn(TransportService, "getForNeed").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });
    vi.spyOn(TransportService, "getSuggestions").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 5, totalCount: 0, totalPages: 0, hasMore: false },
    });
  });

  afterEach(async () => {
    cleanup();
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("renders collapsible route map preview and distance/duration estimate on AdDetail when coordinates exist", async () => {
    const user = userEvent.setup();
    window.localStorage.setItem(THEME_STORAGE_KEY, "dark");

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOfferWithCoords,
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppThemeProvider>
          <AppContextProvider
            value={{
              auth: { token: "jwt-token", firstname: "Mari", lastname: "Kask" },
              setState: vi.fn(),
            }}
          >
            <Routes>
              <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
            </Routes>
          </AppContextProvider>
        </AppThemeProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText("Marsruudi eelvaade", undefined, { timeout: 5000 })
    ).toBeInTheDocument();
    expect(screen.getByText(/~\d+ km \(otse \d+ km\) · ~2 h \d+ min/)).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Marsruudi kaardi eelvaade" })).toBeInTheDocument();

    const toggleBtn = screen.getByRole("button", { name: "Peida kaart" });
    expect(toggleBtn).toHaveAttribute("aria-expanded", "true");
    await user.click(toggleBtn);

    const showBtn = await screen.findByRole("button", { name: "Näita kaarti" });
    expect(showBtn).toHaveAttribute("aria-expanded", "false");
    await user.click(showBtn);
    expect(await screen.findByRole("button", { name: "Peida kaart" })).toHaveAttribute(
      "aria-expanded",
      "true"
    );
  });
});
