import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { CTransportOffers } from "../../configuration";
import { AppContextProvider } from "../../context/AppContext";
import { SnackbarProvider } from "../../context/SnackbarContext";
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

const baseOffer: TransportOfferModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "offer-123",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: true,
  priorCompletedRidesWithViewer: 0,
  contactUnlocked: true,
  remainingSeatCount: 2,
  activeMatchCount: 1,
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
  },
  destinationLocation: {
    id: "loc-2",
    country: "Estonia",
    city: "Tartu",
    address: "Raekoja 1",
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
  startAt: new Date(Date.now() + 4 * 60 * 60 * 1000).toISOString(),
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  instantBookExcludeRecentNoShows: false,
};

describe("AdDetail delete confirmation dialog", () => {
  beforeEach(() => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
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
    await setAppLanguage("et");
    vi.restoreAllMocks();
  });

  it("shows <24h late-cancellation warning and optional reason input when deleting an imminent listing with active matches", async () => {
    const user = userEvent.setup();
    const activeMatch = {
      id: "match-late-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-123",
      submitterUserId: "user-2",
      status: "Accepted" as const,
      createdAt: "2026-12-01T00:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 15,
      acceptedPaymentMethods: ["Cash"] as ("Cash" | "BankTransfer")[],
      submitter: {
        firstName: "Kati",
        lastName: "Kask",
        email: "kati@rideshare.ee",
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
      priorCompletedRidesWithViewer: 0,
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

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOffer,
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [activeMatch],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <SnackbarProvider>
            <Routes>
              <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
              <Route path="/transportoffers" element={<div>Offers List Page</div>} />
            </Routes>
          </SnackbarProvider>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Kustuta$/i }));
    expect(
      await screen.findByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)
    ).toBeInTheDocument();
    expect(
      screen.getByText(/1 eelseisev aktiivne sõidubroneering tühistatakse/i)
    ).toBeInTheDocument();

    const reasonInput = screen.getByLabelText(/Tühistamise põhjus/i);
    await user.type(reasonInput, "Auto läks katki");
    expect(screen.getByText("15 / 300")).toBeInTheDocument();

    const dialogDeleteButtons = screen.getAllByRole("button", { name: /^Kustuta$/i });
    await user.click(dialogDeleteButtons[dialogDeleteButtons.length - 1]);

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        "jwt-owner",
        undefined,
        { reason: "Auto läks katki" }
      );
    });
    expect(await screen.findByText("Offers List Page")).toBeInTheDocument();
  });

  it("omits <24h warning when departure is >24h away while still allowing optional cancellation reason", async () => {
    const user = userEvent.setup();
    const laterOffer: TransportOfferModel = {
      ...baseOffer,
      startAt: new Date(Date.now() + 72 * 60 * 60 * 1000).toISOString(),
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: laterOffer,
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "match-early-1",
            transportNeedId: "need-1",
            transportOfferId: "offer-123",
            submitterUserId: "user-2",
            status: "Accepted",
            createdAt: "2026-12-01T00:00:00Z",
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
            canConfirmAttendance: false,
            canCheckIn: false,
            unreadMessageCount: 0,
            instantBookFallback: false,
          },
        ],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <SnackbarProvider>
            <Routes>
              <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
              <Route path="/transportoffers" element={<div>Offers List Page</div>} />
            </Routes>
          </SnackbarProvider>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: /^Kustuta$/i }));
    expect(
      await screen.findByText(/1 eelseisev aktiivne sõidubroneering tühistatakse/i)
    ).toBeInTheDocument();
    expect(screen.queryByText(/Väljumiseni on jäänud vähem kui 24 tundi/i)).not.toBeInTheDocument();
    expect(screen.getByLabelText(/Tühistamise põhjus/i)).toBeInTheDocument();

    const dialogDeleteButtons = screen.getAllByRole("button", { name: /^Kustuta$/i });
    await user.click(dialogDeleteButtons[dialogDeleteButtons.length - 1]);

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith(CTransportOffers, "offer-123", "jwt-owner");
    });
  });
});
