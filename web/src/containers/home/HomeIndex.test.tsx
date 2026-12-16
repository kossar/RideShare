import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { vi } from "vitest";
import type { TransportAdListModel } from "../../api/types";
import CardContainer from "../../components/card/CardContainer";
import { AppContextProvider } from "../../context/AppContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import TransportOffersIndex from "../transport-offers/TransportOffersIndex";
import HomeIndex from "./HomeIndex";

function mockMatchMedia(matches: boolean) {
  Object.defineProperty(window, "matchMedia", {
    writable: true,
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

describe("HomeIndex responsive sidebar & request cancellation", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("renders compact Next upcoming ride card instead of UpcomingRidesSidebar on mobile/tablet (< lg) viewports", async () => {
    mockMatchMedia(false);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "match-1",
            targetAdId: "offer-99",
            targetAdType: "Offer",
            role: "Passenger",
            originCity: "Tallinn",
            originAddress: "",
            destinationCity: "Pärnu",
            destinationAddress: "",
            startAt: "2027-05-01T10:00:00Z",
            status: "Accepted",
            price: 12,
            seatCount: 1,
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
        ],
        page: 1,
        pageSize: 1,
        totalCount: 1,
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
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
    expect(screen.queryByText(/Järgmised sõidud/i)).not.toBeInTheDocument();
    expect(await screen.findByText(/Järgmine tulevane sõit/i)).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Pärnu/i)).toBeInTheDocument();
    expect(scheduleSpy).toHaveBeenCalledWith("jwt-123", 1, 5, false, expect.any(AbortSignal));
  });

  it("shows pending actions and unread message strip in MobileNextRideCard on < lg viewports", async () => {
    mockMatchMedia(false);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            acceptedPaymentMethods: ["Cash"],
            id: "match-pending-1",
            targetAdId: "offer-99",
            targetAdType: "Offer",
            role: "Driver",
            originCity: "Tallinn",
            originAddress: "Viru 1",
            destinationCity: "Tartu",
            destinationAddress: "Raekoja 1",
            startAt: "2027-05-01T10:00:00Z",
            status: "Submitted",
            price: 15,
            seatCount: 2,
            unreadMessageCount: 3,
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
          },
        ],
        page: 1,
        pageSize: 5,
        totalCount: 1,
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
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/1 kinnitamist ootav taotlus/i)).toBeInTheDocument();
    expect(screen.getByText(/3 lugemata sõnumit/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Vaata üle/i })).toHaveAttribute(
      "href",
      "/my-schedule?tab=needsAction"
    );
  });

  it("navigates from Home search bar with Offers/Requests toggle, route, and date params", async () => {
    mockMatchMedia(false);
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    const TargetProbe = ({ kind }: { kind: string }) => {
      const loc = useLocation();
      return (
        <div>
          Target: {kind} {loc.search}
        </div>
      );
    };

    render(
      <MemoryRouter initialEntries={["/"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/" element={<HomeIndex />} />
            <Route path="/transportoffers" element={<TargetProbe kind="offers" />} />
            <Route path="/transportneeds" element={<TargetProbe kind="needs" />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.click(await screen.findByRole("button", { name: "Soovid" }));
    await user.type(screen.getByLabelText("Alguskoht"), "Tallinn");
    await user.type(screen.getByLabelText("Sihtkoht"), "Tartu");
    await user.type(screen.getByLabelText("Kuupäev"), "2026-12-20");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    expect(
      await screen.findByText(
        "Target: needs ?originCity=Tallinn&destinationCity=Tartu&fromDate=2026-12-20&toDate=2026-12-20"
      )
    ).toBeInTheDocument();
  });

  it("supports anonymous geocode autocomplete, quick city presets, swap, and Home-to-list search parity", async () => {
    mockMatchMedia(false);
    const user = userEvent.setup();
    const getAllSpy = vi
      .spyOn(BaseService, "getAll")
      .mockImplementation(async (endpoint: string) => {
        if (endpoint.startsWith("Locations/geocode")) {
          return {
            ok: true,
            statusCode: 200,
            data: [
              {
                displayName: "Mäo, Järva maakond, Estonia",
                country: "Estonia",
                city: "Mäo",
                address: "Mäo liiklussõlm",
                latitude: 58.9114,
                longitude: 25.6186,
              },
            ],
          };
        }
        return { ok: true, statusCode: 200, data: [] };
      });
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 1 },
    });

    render(
      <MemoryRouter initialEntries={["/"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/" element={<HomeIndex />} />
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    // Anonymous geocode autocomplete in HomeSearchBar origin
    const originInput = await screen.findByLabelText("Alguskoht");
    fireEvent.change(originInput, { target: { value: "Mäo" } });
    await waitFor(() => {
      expect(getAllSpy).toHaveBeenCalledWith(
        "Locations/geocode?q=M%C3%A4o&limit=5",
        null,
        expect.any(AbortSignal)
      );
    });
    await user.click(await screen.findByText("Mäo, Järva maakond, Estonia"));

    // Quick city preset for destination (Paide)
    const destPresetGroup = screen.getByRole("group", {
      name: /Sihtkoht — Kiirvalik linnadest/i,
    });
    await user.click(within(destPresetGroup).getByRole("button", { name: "Paide" }));

    // Swap origin & destination, then swap back
    await user.click(screen.getByRole("button", { name: /Vaheta algus- ja sihtkoht/i }));
    expect(screen.getByLabelText("Alguskoht")).toHaveValue("Paide");
    expect(screen.getByLabelText("Sihtkoht")).toHaveValue("Mäo, Järva maakond, Estonia");
    await user.click(screen.getByRole("button", { name: /Vaheta algus- ja sihtkoht/i }));

    await user.type(screen.getByLabelText("Kuupäev"), "2026-12-20");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    // Navigates to /transportoffers and hydrates AdFilterBar with identical route + corridor + single-day params
    await waitFor(() => {
      expect(getPagedSpy).toHaveBeenCalledWith(
        expect.stringContaining("originCity=M%C3%A4o"),
        null,
        expect.any(AbortSignal)
      );
      const calledUrl = getPagedSpy.mock.calls[0][0];
      expect(calledUrl).toContain("destinationCity=Paide");
      expect(calledUrl).toContain("originLat=58.9114");
      expect(calledUrl).toContain("originLng=25.6186");
      expect(calledUrl).toContain("destLat=58.8856");
      expect(calledUrl).toContain("destLng=25.5572");
      expect(calledUrl).toContain("fromDate=2026-12-20");
      expect(calledUrl).toContain("toDate=2026-12-20");
    });

    expect(await screen.findByLabelText("Alguskoht")).toHaveValue("Mäo");
    expect(screen.getByLabelText("Sihtkoht")).toHaveValue("Paide");
    expect(screen.getByLabelText(/Miinimum kuupäev/i)).toHaveValue("2026-12-20");
  });

  it("mounts UpcomingRidesSidebar and fetches schedule on desktop (>= lg) viewports", async () => {
    mockMatchMedia(true);
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });
    const scheduleSpy = vi.spyOn(TransportService, "getSchedule").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 5, totalCount: 0, totalPages: 0 },
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Jaan", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Järgmised sõidud/i)).toBeInTheDocument();
    await waitFor(() => expect(scheduleSpy).toHaveBeenCalledTimes(1));
  });

  it("renders an error alert with retry instead of empty state when latest ads fetch fails", async () => {
    mockMatchMedia(false);
    const getAllSpy = vi
      .spyOn(BaseService, "getAll")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 0,
        messages: ["Server ei ole kättesaadav."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: [],
      });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <HomeIndex />
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Server ei ole kättesaadav/i)).toBeInTheDocument();
    expect(screen.queryByText(/Hetkel aktiivseid kuulutusi ei ole/i)).not.toBeInTheDocument();

    const user = userEvent.setup();
    const retryButton = screen.getByRole("button", { name: /Proovi uuesti/i });
    await user.click(retryButton);

    expect(await screen.findByText(/Hetkel aktiivseid kuulutusi ei ole/i)).toBeInTheDocument();
    expect(getAllSpy).toHaveBeenCalledTimes(2);
  });
});

describe("CardContainer remaining seats & Full badge", () => {
  const baseOfferAd: TransportAdListModel = {
    acceptedPaymentMethods: ["Cash"],
    id: "offer-1",
    startLocationCity: "Tallinn",
    destinationLocationCity: "Tartu",
    personSeatCount: 3,
    remainingSeatCount: 2,
    price: 12,
    isTransportNeed: false,
    startAt: "2026-12-20T12:00:00Z",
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

  afterEach(async () => {
    await act(async () => {
      await setAppLanguage("et");
    });
  });

  function renderCard(ad: TransportAdListModel) {
    return render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-token", firstname: "Mari", lastname: "Kask" },
            setState: vi.fn(),
          }}
        >
          <CardContainer transportAd={ad} />
        </AppContextProvider>
      </MemoryRouter>
    );
  }

  it("displays remaining seats on offers when partially booked", async () => {
    renderCard(baseOfferAd);

    expect(screen.getByText("Pakkumine: 2 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.queryByText("Täis")).not.toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Offer: 2 / 3 seats left")).toBeInTheDocument();
    expect(screen.queryByText("Full")).not.toBeInTheDocument();
  });

  it("displays Full badge when remainingSeatCount reaches 0", async () => {
    renderCard({ ...baseOfferAd, remainingSeatCount: 0 });

    expect(screen.getByText("Pakkumine: 0 / 3 kohta vaba")).toBeInTheDocument();
    expect(screen.getByText("Täis")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Offer: 0 / 3 seats left")).toBeInTheDocument();
    expect(screen.getByText("Full")).toBeInTheDocument();
  });

  it("renders transport needs without Full badge", () => {
    renderCard({
      ...baseOfferAd,
      id: "need-1",
      isTransportNeed: true,
      personSeatCount: 2,
      remainingSeatCount: null,
    });

    expect(screen.getByText("Soov: 2 kohta")).toBeInTheDocument();
    expect(screen.queryByText("Täis")).not.toBeInTheDocument();
  });

  it("renders View link for unauthenticated guests without forcing login", () => {
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <CardContainer transportAd={baseOfferAd} />
        </AppContextProvider>
      </MemoryRouter>
    );

    const viewLink = screen.getByRole("link", { name: "Vaata" });
    expect(viewLink).toHaveAttribute("href", "/transportoffers/offer-1");
  });

  it("displays Instant Book badge on offer cards when instantBookEnabled is true", async () => {
    renderCard({ ...baseOfferAd, instantBookEnabled: true });

    expect(screen.getByText("Kiirbroneerimine")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Instant Book")).toBeInTheDocument();
  });

  it("displays per-seat price label, driver first name, vehicle summary, and estimated route metrics on CardContainer", async () => {
    renderCard({
      ...baseOfferAd,
      posterFirstName: "Jaan",
      vehicleMake: "Skoda",
      vehicleModel: "Octavia",
      startLatitude: 59.437,
      startLongitude: 24.7536,
      destinationLatitude: 58.378,
      destinationLongitude: 26.729,
    });

    expect(screen.getByText("Hind koha kohta:")).toBeInTheDocument();
    expect(screen.getByText("Jaan")).toBeInTheDocument();
    expect(screen.getByText("Skoda Octavia")).toBeInTheDocument();
    expect(screen.getByText(/~\d+ km · ~2 h \d+ min/)).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("Price per seat:")).toBeInTheDocument();
  });

  it("displays reliability, response speed, and role-split badges on CardContainer in ET and EN", async () => {
    renderCard({
      ...baseOfferAd,
      driverCompletedRidesCount: 5,
      passengerCompletedRidesCount: 2,
      acceptedCancellationCount: 1,
      lateCancellationCount: 1,
      reliableCompletionRatePercent: 87.5,
      medianResponseMinutes: 15,
    });

    expect(screen.getByText("87.5% täituvus")).toBeInTheDocument();
    expect(screen.getByText("Vastab ~15 min")).toBeInTheDocument();
    expect(screen.getByText("5 juhina · 2 reisijana")).toBeInTheDocument();
    expect(screen.getByText("1 hiline (90 p)")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(screen.getByText("87.5% completion")).toBeInTheDocument();
    expect(screen.getByText("Replies ~15 min")).toBeInTheDocument();
    expect(screen.getByText("5 as driver · 2 as passenger")).toBeInTheDocument();
    expect(screen.getByText("1 late (90d)")).toBeInTheDocument();
  });
});
