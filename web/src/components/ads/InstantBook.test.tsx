import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { CTransportOffers } from "../../configuration";
import AdDetail from "../../containers/ads/AdDetail";
import { AppContextProvider } from "../../context/AppContext";
import { SnackbarProvider } from "../../context/SnackbarContext";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import TransportOfferCreateEditSummary from "../TransportOfferCreateEditSummary";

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
  contactUnlocked: false,
  remainingSeatCount: 3,
  activeMatchCount: 0,
  isOnWaitlist: false,
  waitlistCount: 0,
  poster: {
    firstName: "Jaan",
    lastName: "Tamm",
    email: null,
    phoneNumber: null,
    contactUnlocked: false,
    emailConfirmed: true,
    reviewCount: 2,
    averageRating: 4.9,
    driverAverageRating: 4.9,
    driverReviewCount: 2,
    passengerReviewCount: 0,
    driverCompletedRidesCount: 2,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
  },
  startLocation: {
    id: "loc-1",
    country: "Estonia",
    city: "Tallinn",
    address: null,
  },
  destinationLocation: {
    id: "loc-2",
    country: "Estonia",
    city: "Tartu",
    address: null,
  },
  vehicle: {
    id: "veh-1",
    make: "Skoda",
    model: "Octavia",
    number: null,
  },
  availableSeatCount: 3,
  price: 15,
  isAd: true,
  description: "Mugav auto",
  startAt: "2099-12-20T12:00:00Z",
  instantBookEnabled: true,
  instantBookVerifiedOnly: true,
  instantBookExcludeRecentNoShows: true,
  instantBookMinRating: 4.5,
};

describe("Instant Booking UI flows", () => {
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
  });

  afterEach(async () => {
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("displays Instant Book badge/guardrails and handles auto-accept and guardrail fallback feedback", async () => {
    const user = userEvent.setup();

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOffer,
    });
    const reqSpy = vi
      .spyOn(TransportService, "requestForOffer")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: {
          acceptedPaymentMethods: ["Cash"],
          id: "match-fb",
          transportNeedId: "need-1",
          transportOfferId: "offer-123",
          submitterUserId: "user-2",
          status: "Submitted",
          createdAt: "2026-12-01T10:00:00Z",
          personCount: 1,
          availableSeatCount: 3,
          price: 15,
          priorCompletedRidesWithViewer: 0,
          contactUnlocked: false,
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
          instantBookFallback: true,
          instantBookFallbackReason: "EmailNotVerified",
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: {
          acceptedPaymentMethods: ["Cash"],
          id: "match-ib",
          transportNeedId: "need-2",
          transportOfferId: "offer-123",
          submitterUserId: "user-2",
          status: "Accepted",
          createdAt: "2026-12-01T10:00:00Z",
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
          instantBookFallbackReason: null,
        },
      });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    const instantMatches = await screen.findAllByText("Instant Book");
    expect(instantMatches.length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText(/Require verified email/i)).toBeInTheDocument();
    expect(screen.getByText(/No recent no-shows or late cancels/i)).toBeInTheDocument();
    expect(screen.getByText(/Min rating 4\.5★/i)).toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: "Instant Book" }));
    await user.click(screen.getByRole("button", { name: "Book instantly" }));

    await waitFor(() => expect(reqSpy).toHaveBeenCalledTimes(1));
    expect(await screen.findByText(/requires a verified email address/i)).toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: "Instant Book" }));
    await user.click(screen.getByRole("button", { name: "Book instantly" }));

    await waitFor(() => expect(reqSpy).toHaveBeenCalledTimes(2));
    expect(await screen.findByText(/Seat confirmed instantly!/i)).toBeInTheDocument();
  });

  it("allows editing Instant Booking and guardrails in AdEditForm", async () => {
    const user = userEvent.setup();
    const ownerOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      contactUnlocked: true,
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
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      instantBookMinRating: null,
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: ownerOffer,
    });
    const putSpy = vi.spyOn(BaseService, "put").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    await act(async () => {
      await setAppLanguage("en");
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

    await user.click(await screen.findByRole("button", { name: "Edit" }));
    await user.click(screen.getByRole("switch", { name: /Enable Instant Book/i }));
    const reliabilityCheckbox = screen.getByRole("checkbox", {
      name: /Exclude riders with recent no-shows or late cancellations/i,
    });
    expect(reliabilityCheckbox).toBeChecked();
    await user.click(screen.getByRole("checkbox", { name: /Require verified email/i }));
    await user.click(screen.getByRole("combobox", { name: /Minimum passenger rating/i }));
    await user.click(await screen.findByRole("option", { name: "4+ stars" }));

    await user.click(screen.getByRole("button", { name: "Save" }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({
          instantBookEnabled: true,
          instantBookVerifiedOnly: true,
          instantBookExcludeRecentNoShows: true,
          instantBookMinRating: 4,
        }),
        "jwt-owner"
      );
    });
  });

  it("renders Instant Book summary in TransportOfferCreateEditSummary in ET and EN", async () => {
    const draft = {
      ...CreateInitialObjects.initTransportOffer(),
      startLocation: { ...CreateInitialObjects.initLocation(), city: "Tallinn", address: "Viru 1" },
      destinationLocation: {
        ...CreateInitialObjects.initLocation(),
        city: "Tartu",
        address: "Riia 1",
      },
      vehicle: { make: "Skoda", model: "Octavia", number: "123ABC" },
      availableSeatCount: 3,
      price: 15,
      startAt: new Date("2099-12-20T12:00:00Z"),
      instantBookEnabled: true,
      instantBookVerifiedOnly: true,
      instantBookExcludeRecentNoShows: true,
      instantBookMinRating: 4.5,
    };

    render(<TransportOfferCreateEditSummary transportOffer={draft} />);

    expect(screen.getByText("Kiirbroneerimine:")).toBeInTheDocument();
    expect(screen.getByText("Lubatud")).toBeInTheDocument();
    expect(screen.getByText(/Nõua kinnitatud e-posti/i)).toBeInTheDocument();
    expect(
      screen.getByText(/Hiljutiste ilmumata jäämiste ja hiliste tühistamisteta/i)
    ).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(screen.getByText("Instant Booking:")).toBeInTheDocument();
    expect(screen.getByText("Enabled")).toBeInTheDocument();
    expect(screen.getByText(/Require verified email/i)).toBeInTheDocument();
    expect(screen.getByText(/No recent no-shows or late cancels/i)).toBeInTheDocument();
  });

  it("shows Instant Book CTA for explicitly eligible passenger", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...baseOffer,
        instantBookEligible: true,
        instantBookIneligibleReason: null,
      },
    });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    expect(
      await screen.findByText(
        /Your seat is confirmed immediately without waiting for driver approval/i
      )
    ).toBeInTheDocument();
    const ctaButton = await screen.findByRole("button", { name: "Instant Book" });
    await user.click(ctaButton);
    expect(screen.getByRole("button", { name: "Book instantly" })).toBeInTheDocument();
  });

  it("shows unverified-email inline notice and standard request CTAs when instantBookEligible is false", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...baseOffer,
        instantBookMinRating: null,
        instantBookEligible: false,
        instantBookIneligibleReason: "EmailNotVerified",
      },
    });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    expect(
      await screen.findByText(
        /Instant Book does not apply because your email address is not verified\. Submitting sends a standard request for driver approval\./i
      )
    ).toBeInTheDocument();
    expect(
      screen.queryByText(/Your seat is confirmed immediately without waiting for driver approval/i)
    ).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Instant Book" })).not.toBeInTheDocument();

    const requestBtn = await screen.findByRole("button", { name: "Request a seat" });
    await user.click(requestBtn);

    expect(
      screen.getAllByText(
        /Instant Book does not apply because your email address is not verified\. Submitting sends a standard request for driver approval\./i
      )
    ).toHaveLength(2);
    expect(screen.getByRole("button", { name: "Send request" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Book instantly" })).not.toBeInTheDocument();
  });

  it("shows 0-review / minimum rating inline notice and standard request CTAs in EN and ET", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...baseOffer,
        instantBookVerifiedOnly: false,
        instantBookMinRating: 4.5,
        instantBookEligible: false,
        instantBookIneligibleReason: "MinRatingNotMet",
      },
    });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    expect(
      await screen.findByText(
        /Instant Book does not apply because this ride requires a minimum passenger rating of 4\.5★ \(first-time riders without reviews require manual approval\)\. Submitting sends a standard request for driver approval\./i
      )
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Instant Book" })).not.toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: "Request a seat" }));

    expect(
      screen.getAllByText(
        /requires a minimum passenger rating of 4\.5★ \(first-time riders without reviews require manual approval\)/i
      )
    ).toHaveLength(2);
    expect(screen.getByRole("button", { name: "Send request" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Book instantly" })).not.toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("et");
    });

    expect(
      screen.getAllByText(
        /Kiirbroneerimine ei kehti, kuna see sõit eeldab reisija keskmist hinnet vähemalt 4\.5★ \(esmakordsed ilma hinnanguteta reisijad vajavad juhi kinnitust\)\. Esitamisel saadetakse tavataotlus juhi kinnitamiseks\./i
      )
    ).toHaveLength(2);
    expect(screen.getByRole("button", { name: "Saada soov" })).toBeInTheDocument();
  });

  it("shows combined email and rating ineligible notice when both guardrails fail", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...baseOffer,
        instantBookVerifiedOnly: true,
        instantBookMinRating: 4.5,
        instantBookEligible: false,
        instantBookIneligibleReason: "EmailNotVerifiedAndMinRatingNotMet",
      },
    });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    expect(
      await screen.findByText(
        /requires a verified email address and a minimum passenger rating of 4\.5★/i
      )
    ).toBeInTheDocument();
    await user.click(await screen.findByRole("button", { name: "Request a seat" }));
    expect(screen.getByRole("button", { name: "Send request" })).toBeInTheDocument();
  });

  it("shows ReliabilityGuardrailNotMet inline notice and standard request CTAs in EN and ET, and explains fallback notice", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        ...baseOffer,
        instantBookVerifiedOnly: false,
        instantBookExcludeRecentNoShows: true,
        instantBookMinRating: null,
        instantBookEligible: false,
        instantBookIneligibleReason: "ReliabilityGuardrailNotMet",
      },
    });
    vi.spyOn(TransportService, "requestForOffer").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        acceptedPaymentMethods: ["Cash"],
        id: "match-rel-fb",
        transportNeedId: "need-rel-1",
        transportOfferId: "offer-123",
        submitterUserId: "user-2",
        status: "Submitted",
        createdAt: "2026-12-01T10:00:00Z",
        personCount: 1,
        availableSeatCount: 3,
        price: 15,
        priorCompletedRidesWithViewer: 0,
        contactUnlocked: false,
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
        instantBookFallback: true,
        instantBookFallbackReason: "ReliabilityGuardrailNotMet",
      },
    });

    await act(async () => {
      await setAppLanguage("en");
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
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
      </MemoryRouter>
    );

    expect(await screen.findByText(/clean 90-day reliability record/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Instant Book" })).not.toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: "Request a seat" }));
    expect(screen.getByRole("button", { name: "Send request" })).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("et");
    });
    expect(screen.getAllByText(/puhast 90 päeva usaldusväärsust/i).length).toBeGreaterThanOrEqual(
      1
    );

    await act(async () => {
      await setAppLanguage("en");
    });
    await user.click(screen.getByRole("button", { name: "Send request" }));

    expect(
      await screen.findByText(
        /Instant Book excludes passengers with a recent confirmed no-show or repeated late cancellations/i
      )
    ).toBeInTheDocument();
  });
});
