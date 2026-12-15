import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import AdEditForm from "./AdEditForm";

const sampleOffer: TransportOfferModel = {
  acceptedPaymentMethods: ["Cash"],
  id: "offer-edit-1",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: true,
  priorCompletedRidesWithViewer: 0,
  contactUnlocked: true,
  remainingSeatCount: 3,
  activeMatchCount: 0,
  isOnWaitlist: false,
  waitlistCount: 0,
  startLocationId: "loc-1",
  destinationLocationId: "loc-2",
  vehicleId: "veh-1",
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
    color: "Sinine",
    number: "123ABC",
  },
  availableSeatCount: 3,
  price: 15,
  isAd: true,
  description: "Mugav auto",
  startAt: "2099-12-20T12:00:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
  instantBookExcludeRecentNoShows: false,
};

describe("AdEditForm wizard parity", () => {
  afterEach(async () => {
    cleanup();
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("supports saved location/vehicle pickers, LocationAutocomplete coordinates, and DepartureTimePresets", async () => {
    vi.spyOn(BaseService, "getPaged").mockImplementation(async (endpoint) => {
      if (endpoint.startsWith("Locations")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              {
                id: "loc-1",
                country: "Estonia",
                city: "Tallinn",
                address: "Viru 1",
                latitude: 59.437,
                longitude: 24.7536,
              },
              {
                id: "loc-parnu",
                country: "Estonia",
                city: "Pärnu",
                address: "Rüütli 14",
                latitude: 58.3859,
                longitude: 24.4971,
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 1,
          },
        };
      }
      if (endpoint.startsWith("Vehicles")) {
        return {
          ok: true,
          statusCode: 200,
          data: {
            items: [
              { id: "veh-1", make: "Skoda", model: "Octavia", color: "Sinine", number: "123ABC" },
              {
                id: "veh-2",
                make: "Volvo",
                model: "XC60",
                color: "Must",
                defaultSeatCount: 4,
                number: "777VOL",
              },
            ],
            page: 1,
            pageSize: 50,
            totalCount: 2,
            totalPages: 1,
          },
        };
      }
      return {
        ok: true,
        statusCode: 200,
        data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
      };
    });

    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [
        {
          displayName: "Raekoja plats 8, Tartu, Estonia",
          country: "Estonia",
          city: "Tartu",
          address: "Raekoja plats 8",
          latitude: 58.3801,
          longitude: 26.7221,
        },
      ],
    });

    const onSave = vi.fn().mockResolvedValue(undefined);

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <AdEditForm ad={sampleOffer} isNeed={false} onSave={onSave} onCancel={vi.fn()} />
      </AppContextProvider>
    );

    // 1. Pick saved origin via quick-pick chip
    const parnuChips = await screen.findAllByText("Pärnu, Rüütli 14");
    fireEvent.click(parnuChips[0]);

    // 2. Pick geocoded destination via LocationAutocomplete (preserves lat/lng)
    const autocompleteInputs = screen.getAllByLabelText(/Otsi aadressi või linna/i);
    fireEvent.change(autocompleteInputs[1], { target: { value: "Raekoja" } });
    fireEvent.click(
      await screen.findByText("Raekoja plats 8, Tartu, Estonia", undefined, { timeout: 5000 })
    );

    // 3. Pick saved vehicle via dropdown
    fireEvent.mouseDown(screen.getByLabelText(/Vali salvestatud sõiduk/i));
    fireEvent.click(await screen.findByText(/Must Volvo XC60 \(777VOL\)/i));

    // 4. Click DepartureTimePresets chip
    fireEvent.click(screen.getByText(/Homme hommikul/i));

    fireEvent.click(screen.getByText(/^Salvesta$/i));

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledWith(
        expect.objectContaining({
          startLocationId: "loc-parnu",
          startLatitude: 58.3859,
          startLongitude: 24.4971,
          destLocationId: "",
          destCity: "Tartu",
          destAddress: "Raekoja plats 8",
          destLatitude: 58.3801,
          destLongitude: 26.7221,
          vehicleId: "veh-2",
          vehicleColor: "Must",
        }),
        expect.anything()
      );
    });
  });

  it("rejects past departure times inline on DateTimePicker, re-evaluates on ET/EN switch, and clears once a future time is picked", async () => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });

    const expiredOffer: TransportOfferModel = {
      ...sampleOffer,
      startAt: new Date(Date.now() - 86_400_000).toISOString(),
    };

    const onSave = vi.fn().mockResolvedValue(undefined);

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <AdEditForm ad={expiredOffer} isNeed={false} onSave={onSave} onCancel={vi.fn()} />
      </AppContextProvider>
    );

    fireEvent.click(screen.getByText(/^Salvesta$/i));

    expect(await screen.findByText("Algusaeg peab olema tulevikus")).toBeInTheDocument();
    expect(onSave).not.toHaveBeenCalled();

    const startAtInputEt = screen.getByLabelText(/Algusaeg/i);
    expect(startAtInputEt).toHaveAttribute("aria-invalid", "true");

    await act(async () => {
      await setAppLanguage("en");
    });

    expect(await screen.findByText("Departure time must be in the future")).toBeInTheDocument();
    expect(screen.queryByText("Algusaeg peab olema tulevikus")).not.toBeInTheDocument();
    expect(screen.getByLabelText(/Departure time/i)).toHaveAttribute("aria-invalid", "true");

    // Pick a future preset and verify error clears and Save succeeds
    fireEvent.click(screen.getByText(/Tomorrow morning/i));

    await waitFor(() => {
      expect(screen.queryByText("Departure time must be in the future")).not.toBeInTheDocument();
    });

    fireEvent.click(screen.getByText(/^Save$/i));

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledTimes(1);
    });
  });

  it("enforces occupied-seat floor from legRemainingSeatCounts and protects bookedStopIds", async () => {
    vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });

    const bookedOffer: TransportOfferModel = {
      ...sampleOffer,
      availableSeatCount: 3,
      remainingSeatCount: 1,
      legRemainingSeatCounts: [1, 2, 3],
      activeMatchCount: 2,
      bookedStopIds: ["stop-paide", "stop-poltsamaa"],
      stopLocations: [
        { id: "stop-paide", orderIndex: 0, city: "Paide", address: "Keskväljak 5" },
        { id: "stop-poltsamaa", orderIndex: 1, city: "Põltsamaa", address: "Kesk 2" },
        { id: "stop-puurmani", orderIndex: 2, city: "Puurmani", address: "Tallinna mnt 1" },
      ],
    };

    const onSave = vi.fn().mockResolvedValue(undefined);

    render(
      <AppContextProvider
        value={{
          auth: { token: "jwt-owner", firstname: "Jaan", lastname: "Tamm" },
          setState: vi.fn(),
        }}
      >
        <AdEditForm ad={bookedOffer} isNeed={false} onSave={onSave} onCancel={vi.fn()} />
      </AppContextProvider>
    );

    // Occupied-seat floor helper text (3 - min([1, 2, 3]) = 2 occupied -> min 2)
    expect(screen.getByText(/Hetkel hõivatud 2 kohta \(miinimum 2\)/i)).toBeInTheDocument();

    // Booked stops show locked indicator and disable removal / invalid swapping
    expect(screen.getAllByText(/Broneeringuga lukustatud/i)).toHaveLength(2);
    const removeButtons = screen.getAllByRole("button", { name: /Eemalda peatus/i });
    expect(removeButtons[0]).toBeDisabled();
    expect(removeButtons[1]).toBeDisabled();
    expect(removeButtons[2]).toBeEnabled();

    const moveDownButtons = screen.getAllByRole("button", { name: /Liiguta peatus alla/i });
    const moveUpButtons = screen.getAllByRole("button", { name: /Liiguta peatus üles/i });
    // Paide (booked) cannot swap down with Põltsamaa (booked); Põltsamaa cannot swap up with Paide
    expect(moveDownButtons[0]).toBeDisabled();
    expect(moveUpButtons[1]).toBeDisabled();
    // Unbooked Puurmani can move up past Põltsamaa
    expect(moveUpButtons[2]).toBeEnabled();

    // Lowering seats below 2 shows inline error and blocks onSave
    const seatInput = screen.getByLabelText(/Vabade kohtade arv/i);
    fireEvent.change(seatInput, { target: { value: "1" } });
    fireEvent.click(screen.getByText(/^Salvesta$/i));

    expect(
      await screen.findByText(/Peab olema vähemalt 2 \(2 kohta on juba broneeritud\)/i)
    ).toBeInTheDocument();
    expect(seatInput).toHaveAttribute("aria-invalid", "true");
    expect(onSave).not.toHaveBeenCalled();

    // Raising seats back to minimum allowed (2) succeeds
    fireEvent.change(seatInput, { target: { value: "2" } });
    fireEvent.click(screen.getByText(/^Salvesta$/i));

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledWith(expect.objectContaining({ count: 2 }), expect.anything());
    });
  });
});
