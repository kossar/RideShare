import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { TransportOfferModel } from "../../api/types";
import { AppContextProvider } from "../../context/AppContext";
import { setAppLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import AdEditForm from "./AdEditForm";

const sampleOffer: TransportOfferModel = {
  id: "offer-edit-1",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: true,
  contactUnlocked: true,
  remainingSeatCount: 3,
  activeMatchCount: 0,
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
    const user = userEvent.setup({ delay: null });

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
    const parnuChips = await screen.findAllByRole("button", { name: "Pärnu, Rüütli 14" });
    await user.click(parnuChips[0]);

    // 2. Pick geocoded destination via LocationAutocomplete (preserves lat/lng)
    const autocompleteInputs = screen.getAllByLabelText(/Otsi aadressi või linna/i);
    await user.click(autocompleteInputs[1]);
    await user.type(autocompleteInputs[1], "Raekoja");
    await user.click(
      await screen.findByText("Raekoja plats 8, Tartu, Estonia", undefined, { timeout: 5000 })
    );

    // 3. Pick saved vehicle via dropdown
    await user.click(screen.getByLabelText(/Vali salvestatud sõiduk/i));
    await user.click(await screen.findByRole("option", { name: /Must Volvo XC60 \(777VOL\)/i }));

    // 4. Click DepartureTimePresets chip
    await user.click(screen.getByRole("button", { name: /Homme hommikul/i }));

    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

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
    const user = userEvent.setup({ delay: null });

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

    await user.click(screen.getByRole("button", { name: /^Salvesta$/i }));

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
    await user.click(screen.getByRole("button", { name: /Tomorrow morning/i }));

    await waitFor(() => {
      expect(screen.queryByText("Departure time must be in the future")).not.toBeInTheDocument();
    });

    await user.click(screen.getByRole("button", { name: /^Save$/i }));

    await waitFor(() => {
      expect(onSave).toHaveBeenCalledTimes(1);
    });
  });
});
