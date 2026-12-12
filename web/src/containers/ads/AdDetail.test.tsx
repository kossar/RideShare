import {
  act,
  render,
  screen,
  waitFor,
  waitForElementToBeRemoved,
  within,
} from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { vi } from "vitest";
import type { TransportNeedModel, TransportOfferModel } from "../../api/types";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContextProvider } from "../../context/AppContext";
import { SnackbarProvider } from "../../context/SnackbarContext";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../../context/ThemeContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { AccountService } from "../../services/AccountService";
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
    subscribeNotifications: vi.fn(() => () => {}),
    subscribeRideChat: vi.fn(() => () => {}),
  },
}));

const baseOffer: TransportOfferModel = {
  id: "offer-123",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: false,
  contactUnlocked: true,
  remainingSeatCount: 3,
  activeMatchCount: 0,
  poster: {
    firstName: "Jaan",
    lastName: "Tamm",
    email: "jaan@rideshare.ee",
    phoneNumber: "+372 5551 2345",
    contactUnlocked: true,
    emailConfirmed: true,
    reviewCount: 0,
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
};

describe("AdDetail page", () => {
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

  it("shows full ride details and poster contact info, hiding owner actions for non-owners", async () => {
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOffer,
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

    expect(await screen.findByText(/Viru 1, Tallinn, Estonia/i)).toBeInTheDocument();
    expect(screen.getByText(/Raekoja 1, Tartu, Estonia/i)).toBeInTheDocument();
    expect(screen.getByText("Hind koha kohta")).toBeInTheDocument();
    expect(screen.getByText("15 € / koht")).toBeInTheDocument();
    expect(screen.getByText(/Skoda Octavia \(123ABC\)/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Jaan Tamm" })).toHaveAttribute(
      "href",
      "/users/user-1"
    );
    expect(screen.getByText(/E-mail kinnitatud/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "jaan@rideshare.ee" })).toHaveAttribute(
      "href",
      "mailto:jaan@rideshare.ee"
    );
    expect(screen.getByRole("link", { name: "+372 5551 2345" })).toHaveAttribute(
      "href",
      "tel:+372 5551 2345"
    );
    expect(screen.queryByRole("button", { name: /^Muuda$/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Kustuta$/i })).not.toBeInTheDocument();
  });

  it("hides poster contact PII, exact address, and plate number before acceptance and shows privacy notice", async () => {
    const lockedOffer: TransportOfferModel = {
      ...baseOffer,
      isOwner: false,
      contactUnlocked: false,
      poster: {
        firstName: "Jaan",
        lastName: "Tamm",
        email: null,
        phoneNumber: null,
        contactUnlocked: false,
        emailConfirmed: true,
        reviewCount: 0,
        driverCompletedRidesCount: 0,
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
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: lockedOffer,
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

    expect(await screen.findByText("Tallinn, Estonia")).toBeInTheDocument();
    expect(screen.getByText("Tartu, Estonia")).toBeInTheDocument();
    expect(screen.getByText("Skoda Octavia")).toBeInTheDocument();
    expect(screen.queryByText(/123ABC/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /jaan@rideshare\.ee/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /\+372 5551 2345/i })).not.toBeInTheDocument();
    expect(
      screen.getByText(
        /Kontaktandmed, täpne pealevõtmise aadress ja auto number avaldatakse pärast kinnitamist/i
      )
    ).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(
      await screen.findByText(
        /Contact details, exact pickup address, and plate number are shared once accepted/i
      )
    ).toBeInTheDocument();
  });

  it("allows owner to edit and delete their ad", async () => {
    const user = userEvent.setup();
    const ownerOffer: TransportOfferModel = { ...baseOffer, isOwner: true };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: ownerOffer,
    });
    const putSpy = vi.spyOn(BaseService, "put").mockResolvedValue({
      ok: true,
      statusCode: 204,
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

    await screen.findByRole("button", { name: /^Muuda$/i });
    await user.click(screen.getByRole("button", { name: /^Muuda$/i }));

    const priceInput = screen.getByLabelText(/Hind/i);
    await user.clear(priceInput);
    await user.type(priceInput, "20");

    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({ id: "offer-123", price: 20 }),
        "jwt-owner"
      );
    });

    expect(await screen.findByText(/Kuulutus on uuendatud/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Kustuta$/i }));
    const dialogDeleteButtons = await screen.findAllByRole("button", { name: /^Kustuta$/i });
    await user.click(dialogDeleteButtons[dialogDeleteButtons.length - 1]);

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith(CTransportOffers, "offer-123", "jwt-owner");
    });
    expect(await screen.findByText("Offers List Page")).toBeInTheDocument();
    expect(await screen.findByText(/Kuulutus on kustutatud/i)).toBeInTheDocument();
  });

  it("renders a transport need detail view without vehicle section", async () => {
    const need: TransportNeedModel = {
      id: "need-456",
      userId: "user-2",
      createdAt: "2026-12-01T10:00:00Z",
      isOwner: false,
      contactUnlocked: true,
      activeMatchCount: 0,
      poster: {
        firstName: "Kati",
        lastName: "Kask",
        email: "kati@rideshare.ee",
        phoneNumber: null,
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
      startLocation: { id: "l1", country: "Estonia", city: "Tartu", address: "Riia 2" },
      destinationLocation: { id: "l2", country: "Estonia", city: "Tallinn", address: "Narva 5" },
      personCount: 2,
      price: 12,
      isAd: true,
      description: "Kaks reisijat",
      startAt: "2026-12-22T09:00:00Z",
    };

    const getSpy = vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: need,
    });

    render(
      <MemoryRouter initialEntries={["/transportneeds/need-456"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportneeds/:id" element={<AdDetail type="need" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Sõidusoov: 2 kohta/i)).toBeInTheDocument();
    expect(getSpy).toHaveBeenCalledWith(
      CTransportNeeds,
      "need-456",
      "jwt-token",
      expect.any(AbortSignal)
    );
    expect(screen.getByText(/Pole lisatud/i)).toBeInTheDocument();
    expect(screen.queryByText(/Sõiduk/i)).not.toBeInTheDocument();
  });

  it("shows remaining seats and Full badge on offers, hides request CTA when full, and refreshes on accept", async () => {
    const user = userEvent.setup();
    const match1 = {
      id: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-123",
      submitterUserId: "user-2",
      status: "Submitted" as const,
      createdAt: "2026-12-01T00:00:00Z",
      personCount: 2,
      availableSeatCount: 3,
      price: 15,
      submitter: {
        firstName: "Kati",
        lastName: "Kask",
        email: "kati@rideshare.ee",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
      },
      contactUnlocked: true,
      canDecide: true,
      canCancel: true,
      canComplete: false,
      canReportNoShow: false,
      canReview: false,
      hasReviewed: false,
      unreadMessageCount: 0,
      instantBookFallback: false,
    };

    const getSpy = vi
      .spyOn(BaseService, "get")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { ...baseOffer, isOwner: true, availableSeatCount: 3, remainingSeatCount: 2 },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { ...baseOffer, isOwner: true, availableSeatCount: 3, remainingSeatCount: 0 },
      });

    vi.spyOn(TransportService, "getForOffer")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [match1],
          page: 1,
          pageSize: 50,
          totalCount: 1,
          totalPages: 1,
          hasMore: false,
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: {
          items: [{ ...match1, status: "Accepted", canDecide: false }],
          page: 1,
          pageSize: 50,
          totalCount: 1,
          totalPages: 1,
          hasMore: false,
        },
      });
    vi.spyOn(TransportService, "accept").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...match1, status: "Accepted", canDecide: false },
    });

    const { unmount } = render(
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

    expect(await screen.findByText("2 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.queryByText("Täis")).not.toBeInTheDocument();

    await user.click(await screen.findByRole("button", { name: /^Kinnita$/i }));

    expect(await screen.findByText("0 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.getByText("Täis")).toBeInTheDocument();
    expect(getSpy).toHaveBeenCalledTimes(2);
    unmount();

    // Non-owner visiting a full offer sees Full badge and cannot submit a new request
    vi.spyOn(BaseService, "get").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: { ...baseOffer, isOwner: false, availableSeatCount: 3, remainingSeatCount: 0 },
    });
    vi.spyOn(TransportService, "getForOffer").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0, hasMore: false },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-other", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText("Täis")).toBeInTheDocument();
    expect(screen.getByText("0 / 3 kohta vaba")).toBeInTheDocument();
    expect(await screen.findByText(/See sõidupakkumine on hetkel täis/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Esita soov$/i })).not.toBeInTheDocument();
  });

  it("allows non-owner to block the ad poster from AdDetail", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOffer,
    });
    const blockSpy = vi.spyOn(AccountService, "blockUser").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "blk-1",
        blockedUserId: "user-1",
        firstName: "Jaan",
        lastName: "Tamm",
        createdAt: "2026-12-08T00:00:00Z",
        hasUpcomingAcceptedRide: true,
      },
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

    const blockBtn = await screen.findByRole("button", { name: /Blokeeri kasutaja/i });
    await user.click(blockBtn);

    expect(await screen.findByText(/Jaan Tamm blokeerimine takistab/i)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Blokeeri$/i }));

    await waitFor(() => {
      expect(blockSpy).toHaveBeenCalledWith("user-1", "jwt-token");
    });
    expect(await screen.findByText(/Kasutaja on blokeeritud/i)).toBeInTheDocument();
    expect(screen.getByText(/endistviisi|kinnitatud tulevane sõit/i)).toBeInTheDocument();
  });

  it("displays and edits structured ride preferences on AdDetail", async () => {
    const user = userEvent.setup();
    const offerWithPrefs: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      luggageSize: "Medium",
      petsAllowed: true,
      smokingAllowed: false,
      flexiblePickup: true,
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: offerWithPrefs,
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
          <Routes>
            <Route path="/transportoffers/:id" element={<AdDetail type="offer" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Sõidu eelistused/i)).toBeInTheDocument();
    expect(screen.getByText(/Keskmine pagas/i)).toBeInTheDocument();
    expect(screen.getByText(/Lemmikloomad lubatud/i)).toBeInTheDocument();
    expect(screen.getByText(/Suitsuvaba/i)).toBeInTheDocument();
    expect(screen.getByText(/Paindlik pealevõtmine/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Muuda$/i }));
    await user.click(screen.getByRole("button", { name: /Suur pagas/i }));
    await user.click(screen.getByRole("button", { name: /Lemmikloomadeta/i }));
    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({
          id: "offer-123",
          luggageSize: "Large",
          petsAllowed: false,
          smokingAllowed: false,
          flexiblePickup: true,
        }),
        "jwt-owner"
      );
    });
  });

  it("renders collapsible route map preview and distance/duration estimate on AdDetail when coordinates exist", async () => {
    const user = userEvent.setup();
    window.localStorage.setItem(THEME_STORAGE_KEY, "dark");

    const offerWithCoords: TransportOfferModel = {
      ...baseOffer,
      startLocation: {
        ...baseOffer.startLocation!,
        latitude: 59.437,
        longitude: 24.7536,
      },
      destinationLocation: {
        ...baseOffer.destinationLocation!,
        latitude: 58.378,
        longitude: 26.729,
      },
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: offerWithCoords,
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

  it("copies canonical listing link and triggers localized snackbar confirmation in ET and EN", async () => {
    const user = userEvent.setup();
    const writeTextMock = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      configurable: true,
      value: { writeText: writeTextMock },
    });

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { ...baseOffer, isOwner: true },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123?edit=1"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Jaan", lastname: "Tamm" },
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

    const copyBtn = await screen.findByRole("button", { name: /Kopeeri link/i });
    await user.click(copyBtn);

    expect(writeTextMock).toHaveBeenCalledWith(
      `${window.location.origin}/transportoffers/offer-123`
    );
    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Kuulutuse link on lõikelauale kopeeritud."
    );

    await act(async () => {
      await setAppLanguage("en");
    });

    const enCopyBtn = await screen.findByRole("button", { name: /Copy link/i });
    await user.click(enCopyBtn);

    await waitFor(() => {
      expect(screen.getByRole("alert")).toHaveTextContent("Listing link copied to clipboard.");
    });
  });

  it("shows error snackbar when copying listing link fails", async () => {
    const user = userEvent.setup();
    Object.defineProperty(navigator, "clipboard", {
      configurable: true,
      value: { writeText: vi.fn().mockRejectedValue(new Error("Permission denied")) },
    });
    const execCommandSpy = vi.fn().mockReturnValue(false);
    Object.defineProperty(document, "execCommand", {
      configurable: true,
      value: execCommandSpy,
    });

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: baseOffer,
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers/offer-123"]}>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Mari", lastname: "Kask" },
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

    await user.click(await screen.findByRole("button", { name: /Kopeeri link/i }));
    expect(await screen.findByRole("alert")).toHaveTextContent("Lingi kopeerimine ebaõnnestus.");
  });

  it("displays affected upcoming match count in Delete and Edit confirmation dialogs when matches exist", async () => {
    const user = userEvent.setup();
    const activeMatch = {
      id: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-123",
      submitterUserId: "user-2",
      status: "Accepted" as const,
      createdAt: "2026-12-01T00:00:00Z",
      personCount: 1,
      availableSeatCount: 3,
      price: 15,
      submitter: {
        firstName: "Kati",
        lastName: "Kask",
        email: "kati@rideshare.ee",
        contactUnlocked: true,
        emailConfirmed: true,
        reviewCount: 0,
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
      canReview: false,
      hasReviewed: false,
      unreadMessageCount: 0,
      instantBookFallback: false,
    };
    const ownerOfferWithMatch: TransportOfferModel = {
      ...baseOffer,
      isOwner: true,
      activeMatchCount: 1,
      startAt: "2099-12-20T12:00:00Z",
    };

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: ownerOfferWithMatch,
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

    // Delete dialog displays affected match count before confirming
    await user.click(await screen.findByRole("button", { name: /^Kustuta$/i }));
    expect(
      await screen.findByText(/1 eelseisev aktiivne sõidubroneering tühistatakse/i)
    ).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^Tühista$/i }));
    await waitForElementToBeRemoved(() => screen.queryByRole("dialog"));

    // Edit with material change (price) opens Edit confirmation dialog showing affected match count
    await user.click(await screen.findByRole("button", { name: /^Muuda$/i }));
    const priceInput = screen.getByLabelText(/Hind/i);
    await user.clear(priceInput);
    await user.type(priceInput, "25");
    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    expect(putSpy).not.toHaveBeenCalled();
    expect(await screen.findByText(/Kinnita kuulutuse muutmine/i)).toBeInTheDocument();
    expect(
      screen.getByText(/1 eelseisva aktiivse sõidubroneeringu osapoolt teavitatakse/i)
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Salvesta muudatused/i }));
    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({ id: "offer-123", price: 25 }),
        "jwt-owner"
      );
    });
    const putPayload = putSpy.mock.calls[0]?.[2] as Record<string, unknown>;
    expect(putPayload).not.toHaveProperty("userId");
    expect(putPayload).not.toHaveProperty("createdAt");
    expect(putPayload).not.toHaveProperty("isOwner");
    expect(putPayload).not.toHaveProperty("remainingSeatCount");
    expect(putPayload).not.toHaveProperty("poster");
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
            id: "match-comp-1",
            transportNeedId: "need-1",
            transportOfferId: "offer-123",
            submitterUserId: "user-2",
            status: "Completed",
            createdAt: "2020-01-01T08:00:00Z",
            personCount: 1,
            availableSeatCount: 3,
            price: 15,
            contactUnlocked: true,
            canDecide: false,
            canCancel: false,
            canComplete: false,
            canReportNoShow: false,
            canReview: true,
            hasReviewed: false,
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
        driverCompletedRidesCount: 1,
        passengerCompletedRidesCount: 5,
        acceptedCancellationCount: 1,
        lateCancellationCount: 1,
        reliableCompletionRatePercent: 83.3,
        medianResponseMinutes: 45,
      },
      contactUnlocked: false,
      canDecide: true,
      canCancel: true,
      canComplete: false,
      canReportNoShow: false,
      canReview: false,
      hasReviewed: false,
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

    expect(screen.getByText("83.3% täituvus")).toBeInTheDocument();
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
            driverCompletedRidesCount: 0,
            passengerCompletedRidesCount: 0,
            acceptedCancellationCount: 0,
            lateCancellationCount: 0,
            instantBookEnabled: false,
            instantBookVerifiedOnly: false,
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
