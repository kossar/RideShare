import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { vi } from "vitest";
import { CTransportOffers } from "../../configuration";
import { AppContextProvider } from "../../context/AppContext";
import TransportOffersIndex from "../../containers/transport-offers/TransportOffersIndex";
import { AlertService } from "../../services/AlertService";
import { BaseService } from "../../services/BaseService";
import { buildAdListEndpoint, parseAdFiltersFromSearchParams } from "./AdFilterBar";

describe("AdFilterBar and TransportOffersIndex URL filter sync", () => {
  afterEach(() => {
    vi.restoreAllMocks();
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
      petsAllowed: "",
      smokingAllowed: "",
      flexiblePickup: "",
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

    const destInput = screen.getByLabelText(/Sihtkoht/i);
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
        },
        "jwt-123"
      );
    });

    expect(await screen.findByText(/Marsruudi teavitus salvestatud!/i)).toBeInTheDocument();
  });

  it("supports quick city presets and LocationAutocomplete for corridor search", async () => {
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

    await user.click(await screen.findByRole("button", { name: /Otsing ja filtrid/i }));

    // Autocomplete corridor origin with a village/junction
    const corridorOriginInput = screen.getByLabelText("Koridori algus");
    fireEvent.change(corridorOriginInput, { target: { value: "Mäo" } });
    await waitFor(() => {
      expect(getAllSpy).toHaveBeenCalledWith(
        "Locations/geocode?q=M%C3%A4o&limit=5",
        "jwt-123",
        expect.any(AbortSignal)
      );
    });
    await user.click(await screen.findByText("Mäo, Järva maakond, Estonia"));

    // Quick city preset for corridor destination (Tartu)
    const destPresetGroup = screen.getByRole("group", {
      name: /Koridori lõpp — Kiirvalik linnadest/i,
    });
    await user.click(within(destPresetGroup).getByRole("button", { name: "Tartu" }));

    await user.click(screen.getByRole("button", { name: /^Otsi$/i }));

    await waitFor(() => {
      const lastCallUrl = getPagedSpy.mock.calls[getPagedSpy.mock.calls.length - 1][0];
      expect(lastCallUrl).toContain("originLat=58.9114");
      expect(lastCallUrl).toContain("originLng=25.6186");
      expect(lastCallUrl).toContain("destLat=58.378");
      expect(lastCallUrl).toContain("destLng=26.729");
    });
  });
});
