import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { CTransportOffers } from "../../configuration";
import { AppContextProvider } from "../../context/AppContext";
import { SnackbarProvider } from "../../context/SnackbarContext";
import { THEME_STORAGE_KEY } from "../../context/ThemeContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { ReviewService } from "../../services/ReviewService";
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
  startAt: "2026-12-20T12:00:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  instantBookExcludeRecentNoShows: false,
};

describe("AdDetail page (stops, auth refresh, reviews, reliability, suggestions)", () => {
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
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("displays ordered intermediate stopLocations on detail view and allows editing them", async () => {
    const user = userEvent.setup();
    const offerWithStops: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      contactUnlocked: true,
      startAt: "2099-12-20T12:00:00Z",
      stopLocations: [
        {
          id: "stop-2",
          orderIndex: 1,
          city: "Põltsamaa",
          address: "Kesk 2",
          latitude: 58.6525,
          longitude: 25.9706,
          estimatedOffsetMinutes: 95,
        },
        {
          id: "stop-1",
          orderIndex: 0,
          city: "Paide",
          address: "Keskväljak 1",
          latitude: 58.8856,
          longitude: 25.5572,
          estimatedOffsetMinutes: 60,
        },
      ],
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: offerWithStops,
    });
    const putSpy = vi.spyOn(BaseService, "put").mockResolvedValue({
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
            </Routes>
          </SnackbarProvider>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Vahepeatused/i)).toBeInTheDocument();
    expect(screen.getByText(/Keskväljak 1, Paide/i)).toBeInTheDocument();
    expect(screen.getByText(/\+60 min/i)).toBeInTheDocument();
    expect(screen.getByText(/Kesk 2, Põltsamaa/i)).toBeInTheDocument();
    expect(screen.getByText(/\+95 min/i)).toBeInTheDocument();

    // Edit and remove the second stop, then save
    await user.click(screen.getByRole("button", { name: /^Muuda$/i }));
    const removeButtons = screen.getAllByRole("button", { name: /Eemalda peatus/i });
    await user.click(removeButtons[1]);
    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({
          id: "offer-123",
          stopLocations: [
            expect.objectContaining({
              orderIndex: 0,
              city: "Paide",
              address: "Keskväljak 1",
              estimatedOffsetMinutes: 60,
            }),
          ],
        }),
        "jwt-owner"
      );
    });
  });

  it("preserves active AdEditForm edits and uses refreshed token across silent JWT refresh", async () => {
    const user = userEvent.setup();
    const makeJwt = (userId: string, jti: string) =>
      `hdr.${window.btoa(JSON.stringify({ nameid: userId, jti }))}.sig`;
    const jwtInitial = makeJwt("user-1", "1");
    const jwtRefreshed = makeJwt("user-1", "2");

    const ownerOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      startAt: "2099-12-20T12:00:00Z",
    };

    const getSpy = vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: ownerOffer,
    });
    const putSpy = vi.spyOn(BaseService, "put").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const StatefulHarness = () => {
      const [token, setToken] = useState(jwtInitial);
      return (
        <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
          <AppContextProvider
            value={{
              auth: { token, firstname: "Jaan", lastname: "Tamm" },
              setState: vi.fn(),
            }}
          >
            <SnackbarProvider>
              <button type="button" onClick={() => setToken(jwtRefreshed)}>
                Refresh Token
              </button>
              <Routes>
                <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
              </Routes>
            </SnackbarProvider>
          </AppContextProvider>
        </MemoryRouter>
      );
    };

    render(<StatefulHarness />);

    await user.click(await screen.findByRole("button", { name: /^Muuda$/i }));
    const priceInput = screen.getByLabelText(/Hind/i);
    await user.clear(priceInput);
    await user.type(priceInput, "33");

    await user.click(screen.getByRole("button", { name: "Refresh Token" }));

    expect(getSpy).toHaveBeenCalledTimes(1);
    expect(screen.getByLabelText(/Hind/i)).toHaveValue(33);

    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({ id: "offer-123", price: 33 }),
        jwtRefreshed
      );
    });
  });

  it("allows unauthenticated guests to preview public ride details and navigate to /identity/login with return state", async () => {
    const user = userEvent.setup();
    const publicPreviewOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: false,
      contactUnlocked: false,
      poster: {
        firstName: "Jaan",
        lastName: null,
        email: null,
        phoneNumber: null,
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 2,
        averageRating: 4.8,
        driverAverageRating: 4.8,
        driverReviewCount: 2,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
      startLocation: { id: "loc-1", country: "Estonia", city: "Tallinn", address: null },
      destinationLocation: { id: "loc-2", country: "Estonia", city: "Tartu", address: null },
      vehicle: { id: "veh-1", make: "Skoda", model: "Octavia", number: null },
    };

    const getSpy = vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: publicPreviewOffer,
    });

    const LoginProbe = () => {
      const loc = useLocation();
      const state = loc.state as { from?: { pathname?: string } } | null;
      return <div>Login From: {state?.from?.pathname}</div>;
    };

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
            <Route path="/identity/login" element={<LoginProbe />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Tallinn, Estonia")).toBeInTheDocument();
    expect(screen.getByText("Tartu, Estonia")).toBeInTheDocument();
    expect(screen.getByText("Skoda Octavia")).toBeInTheDocument();
    expect(screen.getByText("Jaan")).toBeInTheDocument();
    expect(screen.queryByText(/123ABC/i)).not.toBeInTheDocument();
    expect(getSpy).toHaveBeenCalledWith(
      CTransportOffers,
      "offer-123",
      null,
      expect.any(AbortSignal)
    );

    const signInCta = screen.getByRole("link", { name: "Sign in to request a seat" });
    await user.click(signInCta);
    expect(await screen.findByText("Login From: /transportoffers/offer-123")).toBeInTheDocument();
  });

  it("hides seat-request form with expired notice on departed offers", async () => {
    const expiredOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: false,
      startAt: "2020-01-01T10:00:00Z",
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: expiredOffer,
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-passenger", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(
      await screen.findByText(/See sõit on juba väljunud ega võta enam kohasoove vastu\./i)
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();
  });

  it("shows inline ReviewDialog on completed unreviewed rides on AdDetail", async () => {
    const user = userEvent.setup();
    const expiredOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: false,
      startAt: "2020-01-01T10:00:00Z",
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: expiredOffer,
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "match-comp-1",
            transportNeedId: "need-1",
            transportOfferId: "offer-123",
            submitterUserId: "user-2",
            status: "Completed",
            createdAt: "2020-01-01T08:00:00Z",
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
            canReview: true,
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
    const reviewSpy = vi.spyOn(ReviewService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "rev-1",
        transportId: "match-comp-1",
        reviewerId: "user-2",
        reviewerName: "Mari Kask",
        revieweeId: "user-1",
        rating: 5,
        isPublished: false,
        publishedAt: null,
        createdAt: "2026-12-12T00:00:00Z",
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-passenger", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/^Lõpetatud$/i)).toBeInTheDocument();
    await user.click(screen.getByText(/^Hinda sõitu$/i));

    const dialog = await screen.findByRole("dialog");
    expect(dialog).toHaveTextContent("Jaan Tamm");
    expect(dialog).toHaveTextContent("Tallinn → Tartu");

    await user.click(within(dialog).getByRole("button", { name: /Saada hinnang/i }));
    await waitFor(() => {
      expect(reviewSpy).toHaveBeenCalledWith(
        { transportId: "match-comp-1", rating: 5, comment: null },
        "jwt-passenger"
      );
    });
    expect(await screen.findByText(/Aitäh! Sinu hinnang on salvestatud\./i)).toBeInTheDocument();
    expect(screen.getByText(/^Hinnatud$/i)).toBeInTheDocument();
  }, 30000);

  it("renders poster and match submitter reliability metrics in AdDetailView and MatchCard", async () => {
    const reliableOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      poster: {
        ...baseOffer.poster!,
        driverCompletedRidesCount: 6,
        passengerCompletedRidesCount: 2,
        acceptedCancellationCount: 1,
        lateCancellationCount: 0,
        reliableCompletionRatePercent: 88.9,
        medianResponseMinutes: 12,
      },
    };
    const reliableMatch = {
      id: "match-rel-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-123",
      submitterUserId: "user-2",
      status: "Submitted" as const,
      createdAt: "2026-12-01T00:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 15,
      submitter: {
        firstName: "Kati",
        lastName: "Kask",
        email: null,
        phoneNumber: null,
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 4,
        averageRating: 4.9,
        driverAverageRating: 5.0,
        driverReviewCount: 1,
        passengerAverageRating: 4.9,
        passengerReviewCount: 3,
        driverCompletedRidesCount: 1,
        passengerCompletedRidesCount: 5,
        acceptedCancellationCount: 1,
        lateCancellationCount: 1,
        reliableCompletionRatePercent: 83.3,
        medianResponseMinutes: 45,
      },
      contactUnlocked: false,
      priorCompletedRidesWithViewer: 0,
      acceptedPaymentMethods: ["Cash"] as ("Cash" | "BankTransfer")[],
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

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: reliableOffer,
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [reliableMatch],
        page: 1,
        pageSize: 50,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("88.9% täituvus")).toBeInTheDocument();
    expect(screen.getByText("Vastab ~12 min")).toBeInTheDocument();
    expect(screen.getByText("6 juhina · 2 reisijana")).toBeInTheDocument();
    expect(screen.getByText("1 tühistamine (90 p)")).toBeInTheDocument();

    expect(await screen.findByText("83.3% täituvus")).toBeInTheDocument();
    expect(screen.getByText("Vastab ~45 min")).toBeInTheDocument();
    expect(screen.getByText("1 juhina · 5 reisijana")).toBeInTheDocument();
    expect(screen.getByText("1 hiline (90 p)")).toBeInTheDocument();
  });

  it("displays opposite-side match suggestions on AdDetail when available", async () => {
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...baseOffer, isOwner: true },
    });
    vi.spyOn(TransportService, "getSuggestions").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "need-sug-1",
            startLocationCity: "Tallinn",
            destinationLocationCity: "Tartu",
            personSeatCount: 2,
            price: 12,
            isTransportNeed: true,
            startAt: "2026-12-20T13:00:00Z",
            createdAt: "2026-12-01T11:00:00Z",
            userCanView: true,
            posterFirstName: "Kati",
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
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 1,
        totalPages: 1,
        hasMore: false,
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/1 sobiv sõidusoov on juba saadaval/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Vaata$/i })).toHaveAttribute(
      "href",
      "/transportneeds/need-sug-1"
    );
  });
});
