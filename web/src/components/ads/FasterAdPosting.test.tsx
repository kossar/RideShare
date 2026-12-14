import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { LocationModel, TransportAdListModel, VehicleModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { AccountService } from "../../services/AccountService";
import { BaseService } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import TransportNeedCreateEdit from "../../containers/transport-needs/TransportNeedCreateEdit";
import TransportOfferCreateEdit from "../../containers/transport-offers/TransportOfferCreateEdit";
import LocationCreateEdit from "../LocationCreateEdit";

const mockNavigate = vi.fn();
vi.mock("react-router-dom", async (importOriginal) => {
  const actual = await importOriginal<typeof import("react-router-dom")>();
  return {
    ...actual,
    useNavigate: () => mockNavigate,
  };
});

const SAVED_LOCATIONS: LocationModel[] = [
  {
    id: "loc-parnu",
    country: "Eesti",
    city: "Pärnu",
    address: "Rüütli 14",
    latitude: 58.3859,
    longitude: 24.4971,
  },
  {
    id: "loc-tartu",
    country: "Eesti",
    city: "Tartu",
    address: "Raekoja plats 1",
    latitude: 58.378,
    longitude: 26.729,
  },
  {
    id: "loc-tallinn",
    country: "Eesti",
    city: "Tallinn",
    address: "Viru väljak 4",
    latitude: 59.437,
    longitude: 24.7536,
  },
];

const RECENT_ADS: TransportAdListModel[] = [
  {
    id: "ad-1",
    startLocationCity: "Tallinn",
    destinationLocationCity: "Tartu",
    personSeatCount: 2,
    price: 12,
    isTransportNeed: false,
    startAt: "2027-01-10T10:00:00Z",
    createdAt: "2026-12-01T10:00:00Z",
    userCanView: true,
    posterEmailConfirmed: true,
    posterReviewCount: 0,
    driverCompletedRidesCount: 0,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
    instantBookEnabled: false,
    instantBookVerifiedOnly: false,
    pendingRequestCount: 0,
    unreadMessageCount: 0,
  },
  {
    id: "ad-2",
    startLocationCity: "Tartu",
    destinationLocationCity: "Tallinn",
    personSeatCount: 2,
    price: 12,
    isTransportNeed: false,
    startAt: "2027-01-11T10:00:00Z",
    createdAt: "2026-12-02T10:00:00Z",
    userCanView: true,
    posterEmailConfirmed: true,
    posterReviewCount: 0,
    driverCompletedRidesCount: 0,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
    instantBookEnabled: false,
    instantBookVerifiedOnly: false,
    pendingRequestCount: 0,
    unreadMessageCount: 0,
  },
  {
    id: "ad-3",
    startLocationCity: "Tallinn",
    destinationLocationCity: "Pärnu",
    personSeatCount: 2,
    price: 10,
    isTransportNeed: false,
    startAt: "2027-01-12T10:00:00Z",
    createdAt: "2026-12-03T10:00:00Z",
    userCanView: true,
    posterEmailConfirmed: true,
    posterReviewCount: 0,
    driverCompletedRidesCount: 0,
    passengerCompletedRidesCount: 0,
    acceptedCancellationCount: 0,
    lateCancellationCount: 0,
    instantBookEnabled: false,
    instantBookVerifiedOnly: false,
    pendingRequestCount: 0,
    unreadMessageCount: 0,
  },
];

const SAVED_VEHICLES: VehicleModel[] = [
  { id: "veh-1", userId: "user-1", make: "Volvo", model: "V60", number: "123ABC" },
];

function mockWizardDataEndpoints() {
  vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
    if (endpoint.startsWith("Locations")) {
      return {
        ok: true,
        statusCode: 200,
        data: { items: SAVED_LOCATIONS, page: 1, pageSize: 50, totalCount: 3, totalPages: 1 },
      };
    }
    if (endpoint.startsWith("Vehicles")) {
      return {
        ok: true,
        statusCode: 200,
        data: { items: SAVED_VEHICLES, page: 1, pageSize: 50, totalCount: 1, totalPages: 1 },
      };
    }
    if (endpoint.startsWith("TransportOffers/mine") || endpoint.startsWith("TransportNeeds/mine")) {
      return {
        ok: true,
        statusCode: 200,
        data: { items: RECENT_ADS, page: 1, pageSize: 20, totalCount: 3, totalPages: 1 },
      };
    }
    return {
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    };
  });
}

describe("Faster ad posting wizard UX", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
    mockNavigate.mockReset();
  });

  it("renders quick-pick chips for saved locations and selects on one click", async () => {
    const user = userEvent.setup();
    const onSelect = vi.fn();

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <LocationCreateEdit
          location={{ country: "", province: "", city: "", address: "", description: "" }}
          locationErrors={ValidationInitializer.initialLocationValidationState()}
          setLocation={vi.fn()}
          savedLocations={SAVED_LOCATIONS}
          selectedLocationId="loc-parnu"
          onSelectSavedLocation={onSelect}
        />
      </AppContextProvider>
    );

    const parnuChip = screen.getByRole("button", { name: "Pärnu, Rüütli 14" });
    const tartuChip = screen.getByRole("button", { name: "Tartu, Raekoja plats 1" });

    expect(parnuChip).toHaveAttribute("aria-pressed", "true");
    expect(tartuChip).toHaveAttribute("aria-pressed", "false");

    await user.click(tartuChip);
    expect(onSelect).toHaveBeenCalledWith("loc-tartu");
  });

  it("auto-preselects frequent/recent locations, swaps route, applies time preset, and posts outbound + return offer", async () => {
    mockWizardDataEndpoints();
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-out", vehicleId: "veh-1" },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-ret", vehicleId: "veh-1" },
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Most frequent origin (Tallinn) and destination (Tartu) are auto-preselected
    expect(await screen.findByDisplayValue("Tallinn")).toBeInTheDocument();
    expect(screen.getByDisplayValue("Viru väljak 4")).toBeInTheDocument();
    expect(screen.getByText("Tallinn, Viru väljak 4 → Tartu, Raekoja plats 1")).toBeInTheDocument();

    // One-click swap origin / destination
    await user.click(screen.getByRole("button", { name: /Vaheta algus- ja sihtkoht/i }));
    expect(screen.getByDisplayValue("Tartu")).toBeInTheDocument();
    expect(screen.getByDisplayValue("Raekoja plats 1")).toBeInTheDocument();
    expect(screen.getByText("Tartu, Raekoja plats 1 → Tallinn, Viru väljak 4")).toBeInTheDocument();

    // Advance Step 1 -> Step 2 -> Step 3 -> Step 4 (preselected saved locations + vehicle!)
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    expect(await screen.findByDisplayValue("Tallinn")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    expect(await screen.findByDisplayValue("123ABC")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 4: Details + quick departure preset + return trip
    const seatInput = await screen.findByLabelText(/Vabu kohti/i);
    await user.clear(seatInput);
    await user.type(seatInput, "3");

    const priceInput = screen.getByLabelText(/Hind/i);
    await user.clear(priceInput);
    await user.type(priceInput, "15");

    // Pick "Tomorrow morning" quick preset
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));

    // Check "Also post return trip"
    await user.click(screen.getByRole("checkbox", { name: /Lisa ka tagasisõidu kuulutus/i }));

    // Attempting to advance without return time shows validation error
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    expect(await screen.findByText(/Tagasisõidu algusaeg on kohustuslik/i)).toBeInTheDocument();

    // Enter a return time after outbound (e.g. 20.05.2028 18:00)
    const returnInput = screen.getByLabelText(/Tagasisõidu algusaeg/i);
    await user.click(returnInput);
    await user.keyboard("200520281800");

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 5: Review shows both outbound and return trip summary
    expect(await screen.findByText(/Tagasisõit:/i)).toBeInTheDocument();
    expect(
      screen.getByText(/Viru väljak 4, Tallinn, Eesti → Raekoja plats 1, Tartu, Eesti/i)
    ).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Lõpeta ja salvesta/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
    });

    const firstPayload = postSpy.mock.calls[0][0] as Record<string, unknown>;
    const secondPayload = postSpy.mock.calls[1][0] as Record<string, unknown>;

    expect(firstPayload.startLocationId).toBe("loc-tartu");
    expect(firstPayload.destinationLocationId).toBe("loc-tallinn");
    expect(firstPayload.vehicleId).toBe("veh-1");

    expect(secondPayload.startLocationId).toBe("loc-tallinn");
    expect(secondPayload.destinationLocationId).toBe("loc-tartu");
    expect(secondPayload.vehicleId).toBe("veh-1");
    expect(new Date(String(secondPayload.startAt)).getTime()).toBeGreaterThan(
      new Date(String(firstPayload.startAt)).getTime()
    );

    expect(mockNavigate).toHaveBeenCalledWith("/transportoffers");
  });

  it("handles partial return-trip failure without duplicating outbound offer on retry", async () => {
    mockWizardDataEndpoints();
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-out", vehicleId: "veh-1" },
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Return failed"],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-ret", vehicleId: "veh-1" },
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.type(await screen.findByLabelText(/Vabu kohti/i), "2");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("checkbox", { name: /Lisa ka tagasisõidu kuulutus/i }));
    const returnInput = screen.getByLabelText(/Tagasisõidu algusaeg/i);
    await user.click(returnInput);
    await user.keyboard("200520281800");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const finishBtn = await screen.findByRole("button", { name: /Lõpeta ja salvesta/i });
    await user.click(finishBtn);

    expect(
      await screen.findByText(/Mineku kuulutus loodi, kuid tagasisõidu salvestamine ebaõnnestus/i)
    ).toBeInTheDocument();
    expect(postSpy).toHaveBeenCalledTimes(2);

    // Retry only posts the return trip
    await user.click(finishBtn);
    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(3);
    });
    expect(mockNavigate).toHaveBeenCalledWith("/transportoffers");
  });

  it("supports quick-pick saved chips, preset time, and return trip in TransportNeedCreateEdit", async () => {
    mockWizardDataEndpoints();
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({ ok: true, statusCode: 201, data: { id: "need-out" } })
      .mockResolvedValueOnce({ ok: true, statusCode: 201, data: { id: "need-ret" } });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportNeedCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Pick Pärnu with one click via quick-pick chip in Step 1
    await user.click(await screen.findByRole("button", { name: "Pärnu, Rüütli 14" }));
    expect(screen.getByDisplayValue("Pärnu")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    // Step 2 has auto-preselected Tartu
    expect(await screen.findByDisplayValue("Tartu")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 3: Details
    const personInput = await screen.findByLabelText(/Inimeste arv/i);
    await user.clear(personInput);
    await user.type(personInput, "1");
    await user.click(screen.getByRole("button", { name: /Sel reedel/i }));
    await user.click(screen.getByRole("checkbox", { name: /Lisa ka tagasisõidu kuulutus/i }));
    const returnInput = screen.getByLabelText(/Tagasisõidu algusaeg/i);
    await user.click(returnInput);
    await user.keyboard("210520281800");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
    });
    expect((postSpy.mock.calls[0][0] as Record<string, unknown>).startLocationId).toBe("loc-parnu");
    expect((postSpy.mock.calls[0][0] as Record<string, unknown>).destinationLocationId).toBe(
      "loc-tartu"
    );
    expect((postSpy.mock.calls[1][0] as Record<string, unknown>).startLocationId).toBe("loc-tartu");
    expect((postSpy.mock.calls[1][0] as Record<string, unknown>).destinationLocationId).toBe(
      "loc-parnu"
    );
    expect(mockNavigate).toHaveBeenCalledWith("/transportneeds");
  });

  it("deduplicates duplicate saved location chips in LocationCreateEdit", () => {
    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <LocationCreateEdit
          location={{ country: "", province: "", city: "", address: "", description: "" }}
          locationErrors={ValidationInitializer.initialLocationValidationState()}
          setLocation={vi.fn()}
          savedLocations={[
            { id: "loc-1", country: "Eesti", city: "Tallinn", address: "Viru väljak 4" },
            { id: "loc-2", country: "Eesti", city: "Tallinn", address: "Viru väljak 4" },
            { id: "loc-3", country: "Eesti", city: "Tartu", address: "Raekoja plats 1" },
          ]}
          selectedLocationId="loc-2"
          onSelectSavedLocation={vi.fn()}
        />
      </AppContextProvider>
    );

    const tallinnChips = screen.getAllByRole("button", { name: "Tallinn, Viru väljak 4" });
    expect(tallinnChips).toHaveLength(1);
    expect(tallinnChips[0]).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: "Tartu, Raekoja plats 1" })).toBeInTheDocument();
  });

  it("reuses outbound created location IDs on return trip when new addresses are entered", async () => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: {
          id: "offer-out",
          startLocationId: "created-loc-start",
          destinationLocationId: "created-loc-dest",
          vehicleId: "created-veh-1",
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-ret" },
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    // Step 1: New origin address (opt in to save to profile)
    await user.type(await screen.findByLabelText(/^Linn/i), "Kuressaare");
    await user.type(screen.getByLabelText(/^Aadress/i), "Lossi 1");
    await user.click(
      screen.getByRole("checkbox", { name: /Salvesta see aadress minu profiilile/i })
    );
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 2: New destination address (opt in to save to profile)
    await user.type(await screen.findByLabelText(/^Linn/i), "Haapsalu");
    await user.type(screen.getByLabelText(/^Aadress/i), "Posti 10");
    await user.click(
      screen.getByRole("checkbox", { name: /Salvesta see aadress minu profiilile/i })
    );
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 3: New vehicle (opt in to save to profile)
    await user.type(await screen.findByLabelText(/Reg number/i), "999NEW");
    await user.click(
      screen.getByRole("checkbox", { name: /Salvesta see sõiduk minu profiilile/i })
    );
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 4: Details + return trip
    await user.type(await screen.findByLabelText(/Vabu kohti/i), "2");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("checkbox", { name: /Lisa ka tagasisõidu kuulutus/i }));
    const returnInput = screen.getByLabelText(/Tagasisõidu algusaeg/i);
    await user.click(returnInput);
    await user.keyboard("200520281800");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
    });

    const outboundPayload = postSpy.mock.calls[0][0] as Record<string, unknown>;
    expect(outboundPayload.saveStartLocationToProfile).toBe(true);
    expect(outboundPayload.saveDestinationLocationToProfile).toBe(true);
    expect(outboundPayload.saveVehicleToProfile).toBe(true);

    const returnPayload = postSpy.mock.calls[1][0] as Record<string, unknown>;
    expect(returnPayload.startLocationId).toBe("created-loc-dest");
    expect(returnPayload.destinationLocationId).toBe("created-loc-start");
    expect(returnPayload.startLocation).toBeUndefined();
    expect(returnPayload.destinationLocation).toBeUndefined();
    expect(returnPayload.vehicleId).toBe("created-veh-1");
    expect(returnPayload.vehicle).toBeUndefined();
    expect(mockNavigate).toHaveBeenCalledWith("/transportoffers");
  });

  it("keeps save*ToProfile false by default and sends inline return trip payloads when not saved to profile", async () => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: {
          id: "offer-out",
          startLocationId: "snap-loc-start",
          destinationLocationId: "snap-loc-dest",
          vehicleId: "snap-veh-1",
        },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: { id: "offer-ret" },
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await user.type(await screen.findByLabelText(/^Linn/i), "Kuressaare");
    await user.type(screen.getByLabelText(/^Aadress/i), "Lossi 1");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.type(await screen.findByLabelText(/^Linn/i), "Haapsalu");
    await user.type(screen.getByLabelText(/^Aadress/i), "Posti 10");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.type(await screen.findByLabelText(/Reg number/i), "999NEW");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.type(await screen.findByLabelText(/Vabu kohti/i), "2");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("checkbox", { name: /Lisa ka tagasisõidu kuulutus/i }));
    const returnInput = screen.getByLabelText(/Tagasisõidu algusaeg/i);
    await user.click(returnInput);
    await user.keyboard("200520281800");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
    });

    const outboundPayload = postSpy.mock.calls[0][0] as Record<string, unknown>;
    expect(outboundPayload.saveStartLocationToProfile).toBe(false);
    expect(outboundPayload.saveDestinationLocationToProfile).toBe(false);
    expect(outboundPayload.saveVehicleToProfile).toBe(false);

    const returnPayload = postSpy.mock.calls[1][0] as Record<string, unknown>;
    expect(returnPayload.startLocationId).toBeNull();
    expect(returnPayload.destinationLocationId).toBeNull();
    expect(returnPayload.vehicleId).toBeNull();
    expect(returnPayload.startLocation).toEqual(expect.objectContaining({ city: "Haapsalu" }));
    expect(returnPayload.destinationLocation).toEqual(
      expect.objectContaining({ city: "Kuressaare" })
    );
    expect(returnPayload.vehicle).toEqual(expect.objectContaining({ number: "999NEW" }));
  });

  it("supports adding, reordering, and submitting ordered intermediate stopLocations on offer creation", async () => {
    mockWizardDataEndpoints();
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [
        {
          displayName: "Paide Keskväljak, Paide, Estonia",
          country: "Estonia",
          city: "Paide",
          address: "Keskväljak 1",
          latitude: 58.8856,
          longitude: 25.5572,
        },
      ],
    });
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: { id: "offer-with-stops", vehicleId: "veh-1" },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("123ABC");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Step 4: Details + intermediate stops
    const seatInput = await screen.findByLabelText(/Vabu kohti/i);
    await user.clear(seatInput);
    await user.type(seatInput, "3");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));

    // Add first stop via geocode autocomplete + offset
    await user.click(screen.getByRole("button", { name: /Lisa peatus/i }));
    const stopSearch = screen.getByLabelText(/Otsi peatuse aadressi või asulat/i);
    fireEvent.change(stopSearch, { target: { value: "Paide" } });
    await user.click(await screen.findByText("Paide Keskväljak, Paide, Estonia"));

    const offsetInput = screen.getByLabelText(/Hinnanguline nihe/i);
    await user.type(offsetInput, "60");

    // Add second stop manually and move it up to verify ordering
    await user.click(screen.getByRole("button", { name: /Lisa peatus/i }));
    const cityInputs = screen.getAllByLabelText(/Peatuse linn/i);
    await user.type(cityInputs[1], "Mäo");
    const moveUpButtons = screen.getAllByRole("button", { name: /Liiguta peatus üles/i });
    await user.click(moveUpButtons[1]);

    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    // Review step shows ordered stops
    expect(await screen.findByText(/Vahepeatused:/i)).toBeInTheDocument();
    expect(screen.getByText(/Mäo → Paide, Keskväljak 1 \(\+60 min\)/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Lõpeta ja salvesta/i }));

    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(1);
    });
    const payload = postSpy.mock.calls[0][0] as { stopLocations?: Array<Record<string, unknown>> };
    expect(payload.stopLocations).toEqual([
      {
        id: undefined,
        orderIndex: 0,
        city: "Mäo",
        address: null,
        latitude: null,
        longitude: null,
        estimatedOffsetMinutes: null,
        priceFromStart: null,
      },
      {
        id: undefined,
        orderIndex: 1,
        city: "Paide",
        address: "Keskväljak 1",
        latitude: 58.8856,
        longitude: 25.5572,
        estimatedOffsetMinutes: 60,
        priceFromStart: null,
      },
    ]);
  });

  it("surfaces opposite-side match suggestions immediately after posting when matches exist", async () => {
    mockWizardDataEndpoints();
    vi.spyOn(BaseService, "post").mockResolvedValueOnce({
      ok: true,
      statusCode: 201,
      data: {
        id: "need-new-1",
        startLocation: { country: "Eesti", city: "Tallinn", address: "Viru väljak 4" },
        destinationLocation: { country: "Eesti", city: "Tartu", address: "Raekoja plats 1" },
      },
    });
    vi.spyOn(TransportService, "getSuggestions").mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "offer-existing-1",
            startLocationCity: "Tallinn",
            destinationLocationCity: "Tartu",
            personSeatCount: 3,
            remainingSeatCount: 2,
            price: 12,
            isTransportNeed: false,
            startAt: "2027-05-10T10:00:00Z",
            createdAt: "2026-12-01T10:00:00Z",
            userCanView: true,
            posterFirstName: "Peeter",
            posterEmailConfirmed: true,
            posterReviewCount: 0,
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
        totalCount: 2,
        totalPages: 1,
      },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-1", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportNeedCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const personInput = await screen.findByLabelText(/Inimeste arv/i);
    await user.clear(personInput);
    await user.type(personInput, "1");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    expect(
      await screen.findByText(/2 sobivat sõidupakkumist on juba saadaval/i)
    ).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Vaata$/i })).toHaveAttribute(
      "href",
      "/transportoffers/offer-existing-1"
    );
    expect(screen.getByRole("link", { name: /Vaata minu kuulutust/i })).toHaveAttribute(
      "href",
      "/transportneeds/need-new-1"
    );
    expect(mockNavigate).not.toHaveBeenCalled();
  });

  it("shows inline email verification banner with resend CTA and preserves wizard state on 403 email_verification_required for TransportOffer and TransportNeed", async () => {
    mockWizardDataEndpoints();
    const resendSpy = vi.spyOn(AccountService, "resendConfirmationEmail").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["Sent"] },
    });
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 403,
        errorCode: "email_verification_required",
        messages: ["Verify your email first."],
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 201,
        data: {
          id: "offer-after-verify",
          startLocation: { country: "Eesti", city: "Tallinn", address: "Viru väljak 4" },
          destinationLocation: { country: "Eesti", city: "Tartu", address: "Raekoja plats 1" },
        },
      });
    vi.spyOn(TransportService, "getSuggestions").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 5, totalCount: 0, totalPages: 0 },
    });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("123ABC");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const seatsInput = await screen.findByLabelText(/Vabu kohti/i);
    await user.clear(seatsInput);
    await user.type(seatsInput, "3");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    expect(
      await screen.findByText(/Palun kinnita enne sõitude lisamist või broneerimist oma e-posti/i)
    ).toBeInTheDocument();
    // Review summary remains visible (wizard state not discarded)
    expect(screen.getByRole("button", { name: /Lõpeta ja salvesta/i })).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Saada kinnituskiri uuesti/i }));
    await waitFor(() => {
      expect(resendSpy).toHaveBeenCalledWith("jwt-unverified");
    });
    expect(
      await screen.findByText(/Kinnituskiri saadetud! Palun kontrolli oma postkasti/i)
    ).toBeInTheDocument();

    // Retry submit after verifying -> succeeds with preserved payload
    await user.click(screen.getByRole("button", { name: /Lõpeta ja salvesta/i }));
    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(2);
      expect(mockNavigate).toHaveBeenCalledWith("/transportoffers");
    });

    // TransportNeedCreateEdit also shows inline verification banner on 403 email_verification_required
    cleanup();
    mockNavigate.mockReset();
    postSpy.mockReset();
    postSpy.mockResolvedValueOnce({
      ok: false,
      statusCode: 403,
      errorCode: "email_verification_required",
      messages: ["Verify your email first."],
    });

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportNeedCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const personInput = await screen.findByLabelText(/Inimeste arv/i);
    await user.clear(personInput);
    await user.type(personInput, "2");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    await user.click(await screen.findByRole("button", { name: /Lõpeta ja salvesta/i }));

    expect(
      await screen.findByText(/Palun kinnita enne sõitude lisamist või broneerimist oma e-posti/i)
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Saada kinnituskiri uuesti/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Lõpeta ja salvesta/i })).toBeInTheDocument();
  });

  it("scrolls and focuses inline submit feedback near Finish & save when email verification or submitError triggers in Offer and Need wizards", async () => {
    mockWizardDataEndpoints();
    const scrollSpy = vi.fn();
    Element.prototype.scrollIntoView = scrollSpy;

    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 403,
        errorCode: "email_verification_required",
        messages: ["Verify your email first."],
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Server error while saving offer"],
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 403,
        errorCode: "email_verification_required",
        messages: ["Verify your email first."],
      });

    const user = userEvent.setup();
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportOfferCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("123ABC");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const seatsInput = await screen.findByLabelText(/Vabu kohti/i);
    await user.clear(seatsInput);
    await user.type(seatsInput, "3");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const finishButton = await screen.findByRole("button", { name: /Lõpeta ja salvesta/i });
    await user.click(finishButton);

    const offerFeedback = await screen.findByTestId("wizard-submit-feedback");
    expect(offerFeedback).toBeInTheDocument();
    expect(
      offerFeedback.compareDocumentPosition(finishButton) & Node.DOCUMENT_POSITION_FOLLOWING
    ).toBeTruthy();
    await waitFor(() => {
      expect(scrollSpy).toHaveBeenCalledWith({ behavior: "smooth", block: "nearest" });
      expect(document.activeElement).toBe(offerFeedback);
    });

    // Trigger submitError on retry -> scrolls & focuses again
    scrollSpy.mockClear();
    await user.click(finishButton);
    expect(await screen.findByText("Server error while saving offer")).toBeInTheDocument();
    await waitFor(() => {
      expect(scrollSpy).toHaveBeenCalledWith({ behavior: "smooth", block: "nearest" });
      expect(document.activeElement).toBe(screen.getByTestId("wizard-submit-feedback"));
    });

    // Verify TransportNeedCreateEdit as well
    cleanup();
    scrollSpy.mockClear();

    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { token: "jwt-unverified", firstname: "Mari", lastname: "Tamm" },
            setState: vi.fn(),
          }}
        >
          <TransportNeedCreateEdit />
        </AppContextProvider>
      </MemoryRouter>
    );

    await screen.findByDisplayValue("Tallinn");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));
    await screen.findByDisplayValue("Tartu");
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const personInput = await screen.findByLabelText(/Inimeste arv/i);
    await user.clear(personInput);
    await user.type(personInput, "2");
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));
    await user.click(screen.getByRole("button", { name: /Järgmine/i }));

    const needFinishButton = await screen.findByRole("button", { name: /Lõpeta ja salvesta/i });
    await user.click(needFinishButton);

    const needFeedback = await screen.findByTestId("wizard-submit-feedback");
    expect(
      needFeedback.compareDocumentPosition(needFinishButton) & Node.DOCUMENT_POSITION_FOLLOWING
    ).toBeTruthy();
    await waitFor(() => {
      expect(postSpy).toHaveBeenCalledTimes(3);
      expect(scrollSpy).toHaveBeenCalledWith({ behavior: "smooth", block: "nearest" });
      expect(document.activeElement).toBe(needFeedback);
    });
  });
});
