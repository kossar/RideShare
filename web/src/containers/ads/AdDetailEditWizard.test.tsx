import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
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
    subscribeNotifications: vi.fn(() => () => {}),
    subscribeRideChat: vi.fn(() => () => {}),
  },
}));

const ownerOffer: TransportOfferModel = {
  id: "offer-123",
  userId: "user-1",
  createdAt: "2026-12-01T10:00:00Z",
  isOwner: true,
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
  startLocationId: "loc-1",
  startLocation: {
    id: "loc-1",
    country: "Estonia",
    city: "Tallinn",
    address: "Viru 1",
    latitude: 59.437,
    longitude: 24.7536,
  },
  destinationLocationId: "loc-2",
  destinationLocation: {
    id: "loc-2",
    country: "Estonia",
    city: "Tartu",
    address: "Raekoja 1",
    latitude: 58.378,
    longitude: 26.729,
  },
  vehicleId: "veh-1",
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
  startAt: "2099-12-20T12:00:00Z",
  instantBookEnabled: false,
  instantBookVerifiedOnly: false,
};

describe("AdDetail edit wizard integration", () => {
  beforeEach(() => {
    vi.spyOn(TransportService, "getForOffer").mockResolvedValue({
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
    await act(async () => {
      await setAppLanguage("et");
    });
    vi.restoreAllMocks();
  });

  it("sends selected saved location/vehicle IDs and preserves geocoded coordinates on AdDetail PUT", async () => {
    const user = userEvent.setup({ delay: null });

    vi.spyOn(BaseService, "get").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: ownerOffer,
    });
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
              { id: "veh-1", make: "Skoda", model: "Octavia", number: "123ABC" },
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

    await user.click(await screen.findByRole("button", { name: /^Muuda$/i }));

    // Pick saved origin via quick-pick chip
    const parnuChips = await screen.findAllByRole("button", { name: "Pärnu, Rüütli 14" });
    fireEvent.click(parnuChips[0]);

    // Pick saved vehicle via dropdown
    fireEvent.mouseDown(screen.getByLabelText(/Vali salvestatud sõiduk/i));
    fireEvent.click(await screen.findByRole("option", { name: /Must Volvo XC60 \(777VOL\)/i }));

    // Edit destination details without wiping existing coordinates
    fireEvent.change(screen.getByLabelText(/Sihtkoha lisainfo/i), {
      target: { value: "Raekoja kellatorni ees" },
    });

    // Click DepartureTimePresets chip
    fireEvent.click(screen.getByRole("button", { name: /Homme hommikul/i }));

    fireEvent.click(screen.getByRole("button", { name: /^Salvesta$/i }));

    await waitFor(() => {
      expect(putSpy).toHaveBeenCalledWith(
        CTransportOffers,
        "offer-123",
        expect.objectContaining({
          id: "offer-123",
          startLocationId: "loc-parnu",
          startLocation: undefined,
          destinationLocationId: null,
          destinationLocation: expect.objectContaining({
            city: "Tartu",
            address: "Raekoja 1",
            description: "Raekoja kellatorni ees",
            latitude: 58.378,
            longitude: 26.729,
          }),
          vehicleId: "veh-2",
          vehicle: undefined,
        }),
        "jwt-owner"
      );
    });
  });
});
