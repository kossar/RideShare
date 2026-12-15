import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { vi } from "vitest";
import { CTransportOffers } from "../../configuration";
import { AppContextProvider } from "../../context/AppContext";
import TransportOffersIndex from "../../containers/transport-offers/TransportOffersIndex";
import { setAppLanguage } from "../../i18n";
import { AlertService } from "../../services/AlertService";
import { BaseService } from "../../services/BaseService";
import AdFilterBar, {
  buildAdListEndpoint,
  EMPTY_AD_FILTERS,
  parseAdFiltersFromSearchParams,
  toAdSearchParams,
} from "./AdFilterBar";

describe("AdFilterBar and TransportOffersIndex URL filter sync", () => {
  afterEach(async () => {
    cleanup();
    vi.restoreAllMocks();
    await setAppLanguage("et");
  });

  it("parses and builds query strings accurately", () => {
    const params = new URLSearchParams(
      "originCity=Tallinn&destinationCity=Tartu&maxPrice=15&minSeats=2&sortBy=priceAsc&page=2"
    );
    const parsed = parseAdFiltersFromSearchParams(params);
    expect(parsed).toEqual({
      originCity: "Tallinn",
      destinationCity: "Tartu",
      fromDate: "",
      toDate: "",
      maxPrice: "15",
      minSeats: "2",
      originLat: "",
      originLng: "",
      destLat: "",
      destLng: "",
      maxDetourKm: "",
      luggageSize: "",
      paymentMethod: "",
      petsAllowed: "",
      smokingAllowed: "",
      flexiblePickup: "",
      instantBookOnly: "",
      includeFull: "",
      minRating: "",
      verifiedEmailOnly: "",
      departureWindows: [],
      utcOffsetMinutes: "",
      sortBy: "priceAsc",
      page: 2,
    });

    const endpoint = buildAdListEndpoint(CTransportOffers, parsed, 10);
    expect(endpoint).toContain("page=2");
    expect(endpoint).toContain("pageSize=10");
    expect(endpoint).toContain("originCity=Tallinn");
    expect(endpoint).toContain("destinationCity=Tartu");
    expect(endpoint).toContain("maxPrice=15");
    expect(endpoint).toContain("minSeats=2");
    expect(endpoint).toContain("sortBy=priceAsc");

    const paymentParams = new URLSearchParams("paymentMethod=banktransfer");
    const parsedPayment = parseAdFiltersFromSearchParams(paymentParams);
    expect(parsedPayment.paymentMethod).toBe("BankTransfer");
    expect(buildAdListEndpoint(CTransportOffers, parsedPayment, 10)).toContain(
      "paymentMethod=BankTransfer"
    );

    const prefParams = new URLSearchParams(
      "luggageSize=medium&petsAllowed=true&smokingAllowed=false&flexiblePickup=true"
    );
    const parsedPrefs = parseAdFiltersFromSearchParams(prefParams);
    expect(parsedPrefs.luggageSize).toBe("Medium");
    expect(parsedPrefs.petsAllowed).toBe("true");
    expect(parsedPrefs.smokingAllowed).toBe("false");
    expect(parsedPrefs.flexiblePickup).toBe("true");

    const prefEndpoint = buildAdListEndpoint(CTransportOffers, parsedPrefs, 10);
    expect(prefEndpoint).toContain("luggageSize=Medium");
    expect(prefEndpoint).toContain("petsAllowed=true");
    expect(prefEndpoint).toContain("smokingAllowed=false");
    expect(prefEndpoint).toContain("flexiblePickup=true");

    const verifiedOnlyParsed = parseAdFiltersFromSearchParams(
      new URLSearchParams("verifiedOnly=true")
    );
    expect(verifiedOnlyParsed.verifiedEmailOnly).toBe("true");
  });

  it("initializes from URL params, submits new filters, and resets cleanly", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 3,
        totalPages: 1,
      },
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers?originCity=Tallinn&sortBy=priceAsc"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(getPagedSpy).toHaveBeenCalledWith(
        expect.stringContaining("originCity=Tallinn"),
        null,
        expect.any(AbortSignal)
      );
      expect(getPagedSpy).toHaveBeenCalledWith(
        expect.stringContaining("sortBy=priceAsc"),
        null,
        expect.any(AbortSignal)
      );
    });

    expect(await screen.findByText(/Leitud: 3 tulemust/i)).toBeInTheDocument();

    const destInput = screen.getByLabelText("Sihtkoht");
    await user.type(destInput, "Tartu");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      expect(getPagedSpy).toHaveBeenCalledWith(
        expect.stringContaining("destinationCity=Tartu"),
        null,
        expect.any(AbortSignal)
      );
    });

    await user.click(screen.getByRole("button", { name: /^Lähtesta$/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).not.toContain("originCity=");
      expect(lastCallUrl).not.toContain("destinationCity=");
    });
  });

  it("saves a route alert for active search filters when authenticated", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 0,
        totalPages: 1,
      },
    });
    const createAlertSpy = vi.spyOn(AlertService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "alert-1",
        adType: "Offer",
        originCity: "Tallinn",
        destinationCity: "Tartu",
        maxPrice: 15,
        minSeats: 2,
        matchingActiveCount: 0,
        isActive: true,
        createdAt: "2026-12-08T00:00:00Z",
      },
    });

    render(
      <MemoryRouter
        initialEntries={[
          "/transportoffers?originCity=Tallinn&destinationCity=Tartu&maxPrice=15&minSeats=2",
        ]}
      >
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const saveAlertBtn = await screen.findByRole("button", { name: /Salvesta otsingu teavitus/i });
    await user.click(saveAlertBtn);

    await waitFor(() => {
      expect(createAlertSpy).toHaveBeenCalledWith(
        {
          adType: "Offer",
          originCity: "Tallinn",
          destinationCity: "Tartu",
          fromDate: null,
          toDate: null,
          maxPrice: 15,
          minSeats: 2,
          luggageSize: null,
          petsAllowed: null,
          smokingAllowed: null,
          flexiblePickup: null,
        },
        "jwt-123"
      );
    });

    expect(await screen.findByText(/Marsruudi teavitus salvestatud!/i)).toBeInTheDocument();
  });

  it("supports unified LocationAutocomplete for guests, quick city presets, route swap, and maxDetourKm in More filters", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 10, totalCount: 1, totalPages: 1 },
    });
    const getAllSpy = vi.spyOn(BaseService, "getAll").mockResolvedValue({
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
    });

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    // Autocomplete origin with a village/junction without logging in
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

    // Quick city preset for destination (Tartu) directly in the main route bar
    const destPresetGroup = screen.getByRole("group", {
      name: /Sihtkoht — Kiirvalik linnadest/i,
    });
    await user.click(within(destPresetGroup).getByRole("button", { name: "Tartu" }));

    // Swap Origin and Destination
    await user.click(screen.getByRole("button", { name: /Vaheta algus- ja sihtkoht/i }));
    expect(screen.getByLabelText("Alguskoht")).toHaveValue("Tartu");
    expect(screen.getByLabelText("Sihtkoht")).toHaveValue("Mäo, Järva maakond, Estonia");

    // Swap back to Mäo -> Tartu
    await user.click(screen.getByRole("button", { name: /Vaheta algus- ja sihtkoht/i }));

    // Only maxDetourKm lives inside More filters (no duplicate route/corridor inputs)
    await user.click(screen.getByRole("button", { name: /Rohkem filtreid/i }));
    expect(screen.queryByLabelText("Koridori algus")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Koridori lõpp")).not.toBeInTheDocument();
    const detourInput = screen.getByLabelText(/Maks\. kõrvalepõige \(km\)/i);
    await user.type(detourInput, "30");

    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("originCity=M%C3%A4o");
      expect(lastCallUrl).toContain("destinationCity=Tartu");
      expect(lastCallUrl).toContain("originLat=58.9114");
      expect(lastCallUrl).toContain("originLng=25.6186");
      expect(lastCallUrl).toContain("destLat=58.378");
      expect(lastCallUrl).toContain("destLng=26.729");
      expect(lastCallUrl).toContain("maxDetourKm=30");
    });
  });

  it("keeps core route fields visible by default, shows secondary filter badge & removable chips, and redirects guests from Save Alert to /identity/login", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 10, totalCount: 1, totalPages: 1 },
    });

    const LoginProbe = () => {
      const loc = useLocation();
      const state = loc.state as { from?: { pathname?: string; search?: string } } | null;
      return (
        <div>
          Login Target: {state?.from?.pathname}
          {state?.from?.search}
        </div>
      );
    };

    render(
      <MemoryRouter
        initialEntries={["/transportoffers?originCity=Tallinn&fromDate=2026-12-15&maxPrice=20"]}
      >
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
            <Route path="/identity/login" element={<LoginProbe />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    // Core fields are visible without clicking any toggle
    expect(await screen.findByLabelText("Alguskoht")).toHaveValue("Tallinn");
    expect(screen.getByLabelText("Sihtkoht")).toBeInTheDocument();
    expect(screen.getByLabelText(/Miinimum kuupäev/i)).toHaveValue("2026-12-15");

    // Secondary filter count badge is shown on More filters button
    expect(screen.getByRole("button", { name: /Rohkem filtreid\s*1/i })).toBeInTheDocument();

    // Active filter chips render above results and can be dismissed
    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText("Alguskoht: Tallinn")).toBeInTheDocument();
    expect(within(activeFiltersGroup).getByText("Maksimum hind (€): 20")).toBeInTheDocument();

    const priceChip = within(activeFiltersGroup)
      .getByText("Maksimum hind (€): 20")
      .closest(".MuiChip-root")!;
    await user.click(priceChip.querySelector(".MuiChip-deleteIcon")!);

    await waitFor(() => {
      expect(screen.queryByText("Maksimum hind (€): 20")).not.toBeInTheDocument();
    });

    // Save Alert when logged out navigates to /identity/login with preserved from state
    await user.click(screen.getByRole("button", { name: /Salvesta otsingu teavitus/i }));
    expect(
      await screen.findByText(
        "Login Target: /transportoffers?originCity=Tallinn&fromDate=2026-12-15"
      )
    ).toBeInTheDocument();
  });

  it("toggles instantBookOnly filter on offers and syncs URL/query param", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 1,
        totalPages: 1,
      },
    });

    const parsedInstant = parseAdFiltersFromSearchParams(
      new URLSearchParams("instantBookOnly=true")
    );
    expect(parsedInstant.instantBookOnly).toBe("true");
    expect(buildAdListEndpoint(CTransportOffers, parsedInstant, 10)).toContain(
      "instantBookOnly=true"
    );

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const toggleChip = await screen.findByRole("button", { name: /Ainult kiirbroneeritavad/i });
    await user.click(toggleChip);

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("instantBookOnly=true");
    });

    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText("Kiirbroneerimine")).toBeInTheDocument();
  });

  it("toggles includeFull filter on offers and syncs URL/query param", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 1,
        totalPages: 1,
      },
    });

    const parsedIncludeFull = parseAdFiltersFromSearchParams(
      new URLSearchParams("includeFull=true")
    );
    expect(parsedIncludeFull.includeFull).toBe("true");
    expect(buildAdListEndpoint(CTransportOffers, parsedIncludeFull, 10)).toContain(
      "includeFull=true"
    );

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const toggleChip = await screen.findByRole("button", { name: /Kaasa täis sõidud/i });
    await user.click(toggleChip);

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("includeFull=true");
    });

    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText("Kaasa arvatud täis sõidud")).toBeInTheDocument();
  });

  it("supports minRating and verifiedEmailOnly filters and syncs URL/query params", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 1,
        totalPages: 1,
      },
    });

    const parsedTrust = parseAdFiltersFromSearchParams(
      new URLSearchParams("minRating=4.5&verifiedEmailOnly=true")
    );
    expect(parsedTrust.minRating).toBe("4.5");
    expect(parsedTrust.verifiedEmailOnly).toBe("true");
    const trustEndpoint = buildAdListEndpoint(CTransportOffers, parsedTrust, 10);
    expect(trustEndpoint).toContain("minRating=4.5");
    expect(trustEndpoint).toContain("verifiedEmailOnly=true");

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const verifiedChip = await screen.findByRole("button", {
      name: /Ainult kinnitatud e-mail/i,
    });
    await user.click(verifiedChip);

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("verifiedEmailOnly=true");
    });

    await user.click(screen.getByRole("button", { name: /Rohkem filtreid/i }));
    const minRatingSelect = screen.getByLabelText(/Minimaalne hinne/i);
    await user.click(minRatingSelect);
    await user.click(await screen.findByRole("option", { name: /4\.5\+ tähte/i }));
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("minRating=4.5");
      expect(lastCallUrl).toContain("verifiedEmailOnly=true");
    });

    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText("Kinnitatud e-mail")).toBeInTheDocument();
    expect(within(activeFiltersGroup).getByText("Hinne: 4.5★+")).toBeInTheDocument();
  });

  it("renders zero-result 1-click alert capture CTA including ride preferences", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 0,
        totalPages: 1,
      },
    });
    const createAlertSpy = vi.spyOn(AlertService, "create").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "alert-zero-1",
        adType: "Offer",
        originCity: "Tallinn",
        destinationCity: "Narva",
        luggageSize: "Large",
        petsAllowed: true,
        smokingAllowed: false,
        flexiblePickup: true,
        matchingActiveCount: 0,
        isActive: true,
        createdAt: "2026-12-12T00:00:00Z",
      },
    });

    render(
      <MemoryRouter
        initialEntries={[
          "/transportoffers?originCity=Tallinn&destinationCity=Narva&luggageSize=Large&petsAllowed=true&smokingAllowed=false&flexiblePickup=true",
        ]}
      >
        <AppContextProvider
          value={{
            auth: { token: "jwt-123", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Ühtegi sõidupakkumist ei leitud/i)).toBeInTheDocument();
    const notifyBtn = screen.getByRole("button", {
      name: /Teavita mind, kui sobiv sõit lisatakse/i,
    });
    await user.click(notifyBtn);

    await waitFor(() => {
      expect(createAlertSpy).toHaveBeenCalledWith(
        {
          adType: "Offer",
          originCity: "Tallinn",
          destinationCity: "Narva",
          fromDate: null,
          toDate: null,
          maxPrice: null,
          minSeats: null,
          luggageSize: "Large",
          petsAllowed: true,
          smokingAllowed: false,
          flexiblePickup: true,
        },
        "jwt-123"
      );
    });

    expect(await screen.findByText(/Marsruudi teavitus salvestatud!/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Halda teavitusi/i })).toHaveAttribute(
      "href",
      "/account/profile?tab=alerts"
    );
  });

  it("supports single-sided corridor coordinates and displays active hint and chip", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 10, totalCount: 1, totalPages: 1 },
    });

    const parsedOriginOnly = parseAdFiltersFromSearchParams(
      new URLSearchParams("originLat=58.8856&originLng=25.5572")
    );
    const originOnlyUrl = buildAdListEndpoint(CTransportOffers, parsedOriginOnly, 10);
    expect(originOnlyUrl).toContain("originLat=58.8856");
    expect(originOnlyUrl).toContain("originLng=25.5572");
    expect(originOnlyUrl).not.toContain("destLat=");

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const destPresetGroup = await screen.findByRole("group", {
      name: /Sihtkoht — Kiirvalik linnadest/i,
    });
    await user.click(within(destPresetGroup).getByRole("button", { name: "Tartu" }));

    expect(
      screen.getByText(
        /Ühepoolne koridorifilter on aktiivne — otsitakse sõite punkti Tartu lähedalt/i
      )
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("destLat=58.378");
      expect(lastCallUrl).toContain("destLng=26.729");
      expect(lastCallUrl).not.toContain("originLat=");
    });

    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText(/Koridor kuni: Tartu/i)).toBeInTheDocument();
  });

  it("navigates to /identity/login rather than an unmatched 404 route when an unauthenticated user clicks Save alert for this search", async () => {
    const user = userEvent.setup();
    const createAlertSpy = vi.spyOn(AlertService, "create");

    const LoginRouteProbe = () => {
      const loc = useLocation();
      const state = loc.state as { from?: { pathname?: string; search?: string } } | null;
      return (
        <div>
          Route: {loc.pathname} | From: {state?.from?.pathname}
          {state?.from?.search}
        </div>
      );
    };

    render(
      <MemoryRouter initialEntries={["/transportoffers?originCity=Tallinn&destinationCity=Tartu"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route
              path="/transportoffers"
              element={
                <AdFilterBar
                  adType="Offer"
                  filters={EMPTY_AD_FILTERS}
                  totalCount={0}
                  loading={false}
                  onApply={vi.fn()}
                  onReset={vi.fn()}
                  onSortChange={vi.fn()}
                />
              }
            />
            <Route path="/identity/login" element={<LoginRouteProbe />} />
            <Route path="*" element={<div>Page404</div>} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.click(screen.getByRole("button", { name: /Salvesta otsingu teavitus/i }));

    expect(
      await screen.findByText(
        "Route: /identity/login | From: /transportoffers?originCity=Tallinn&destinationCity=Tartu"
      )
    ).toBeInTheDocument();
    expect(screen.queryByText("Page404")).not.toBeInTheDocument();
    expect(createAlertSpy).not.toHaveBeenCalled();
  });

  it("prevents submitting identical origin and destination cities or coordinates with localized feedback", async () => {
    const user = userEvent.setup();
    const onApply = vi.fn();

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <AdFilterBar
            adType="Offer"
            filters={EMPTY_AD_FILTERS}
            totalCount={0}
            loading={false}
            onApply={onApply}
            onReset={vi.fn()}
            onSortChange={vi.fn()}
          />
        </AppContextProvider>
      </MemoryRouter>
    );

    const originInput = screen.getByLabelText("Alguskoht");
    const destInput = screen.getByLabelText("Sihtkoht");
    await user.type(originInput, "Tallinn");
    await user.type(destInput, " tallinn ");
    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    expect(onApply).not.toHaveBeenCalled();
    expect(await screen.findByText("Alguskoht ja sihtkoht ei tohi olla samad")).toBeInTheDocument();

    await act(async () => {
      await setAppLanguage("en");
    });
    expect(
      await screen.findByText("Origin and destination cannot be the same")
    ).toBeInTheDocument();

    // Selecting distinct destination clears error and submits
    const destPresetGroup = screen.getByRole("group", {
      name: /Destination — Quick cities/i,
    });
    await user.click(within(destPresetGroup).getByRole("button", { name: "Tartu" }));
    expect(screen.queryByText("Origin and destination cannot be the same")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Search$/i }));
    expect(onApply).toHaveBeenCalledTimes(1);
  });

  it("serializes and parses departureWindows and utcOffsetMinutes and toggles multi-select time chips", async () => {
    const user = userEvent.setup();
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [],
        page: 1,
        pageSize: 10,
        totalCount: 2,
        totalPages: 1,
      },
    });

    const parsedWindows = parseAdFiltersFromSearchParams(
      new URLSearchParams(
        "departureWindows=evening&departureWindows=Morning&departureWindows=invalid&utcOffsetMinutes=120"
      )
    );
    expect(parsedWindows.departureWindows).toEqual(["Morning", "Evening"]);
    expect(parsedWindows.utcOffsetMinutes).toBe("120");

    const parsedComma = parseAdFiltersFromSearchParams(
      new URLSearchParams("departureWindows=night,afternoon&utcOffsetMinutes=999")
    );
    expect(parsedComma.departureWindows).toEqual(["Afternoon", "Night"]);
    expect(parsedComma.utcOffsetMinutes).toBe("");

    const serialized = toAdSearchParams(parsedWindows);
    expect(serialized.getAll("departureWindows")).toEqual(["Morning", "Evening"]);
    expect(serialized.get("utcOffsetMinutes")).toBe("120");

    const endpoint = buildAdListEndpoint(CTransportOffers, parsedWindows, 10);
    expect(endpoint).toContain("departureWindows=Morning");
    expect(endpoint).toContain("departureWindows=Evening");
    expect(endpoint).toContain("utcOffsetMinutes=120");

    render(
      <MemoryRouter initialEntries={["/transportoffers"]}>
        <AppContextProvider
          value={{
            auth: { token: null, firstname: "", lastname: "" },
            setState: vi.fn(),
          }}
        >
          <Routes>
            <Route path="/transportoffers" element={<TransportOffersIndex />} />
          </Routes>
        </AppContextProvider>
      </MemoryRouter>
    );

    const timeGroup = await screen.findByRole("group", { name: "Väljumise kellaaeg" });
    await user.click(within(timeGroup).getByRole("button", { name: /Hommik/i }));
    await user.click(within(timeGroup).getByRole("button", { name: /Õhtu/i }));

    const expectedOffset = String(-new Date().getTimezoneOffset() || 0);
    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("departureWindows=Morning");
      expect(lastCallUrl).toContain("departureWindows=Evening");
      expect(lastCallUrl).toContain(`utcOffsetMinutes=${expectedOffset}`);
    });

    const activeFiltersGroup = screen.getByLabelText("Aktiivsed filtrid");
    expect(within(activeFiltersGroup).getByText("Aeg: Hommik (06:00–11:59)")).toBeInTheDocument();
    expect(within(activeFiltersGroup).getByText("Aeg: Õhtu (18:00–23:59)")).toBeInTheDocument();

    // Deselecting all windows clears departureWindows and utcOffsetMinutes
    await user.click(within(timeGroup).getByRole("button", { name: /Hommik/i }));
    await user.click(within(timeGroup).getByRole("button", { name: /Õhtu/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).not.toContain("departureWindows=");
      expect(lastCallUrl).not.toContain("utcOffsetMinutes=");
    });
  });
});
