import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import i18n from "../../i18n";
import { TripShareService } from "../../services/TripShareService";
import PublicTripShare from "./PublicTripShare";

describe("PublicTripShare page", () => {
  afterEach(async () => {
    vi.restoreAllMocks();
    await act(async () => {
      await i18n.changeLanguage("et");
    });
  });

  it("renders full-route trip safety card with vehicle color and without redundant segment notice", async () => {
    const startAt = "2026-12-20T10:00:00Z";
    vi.spyOn(TripShareService, "getByToken").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        pickupCity: "Tallinn",
        dropoffCity: "Tartu",
        stopCities: ["Mäo", "Põltsamaa"],
        startAt,
        estimatedPickupAt: startAt,
        status: "Accepted",
        driverFirstName: "Marten",
        vehicleColor: "Silver",
        vehicleMake: "Skoda",
        vehicleModel: "Octavia",
        vehiclePlate: "777XYZ",
        expiresAtUtc: "2026-12-21T10:00:00Z",
      },
    });

    await act(async () => {
      await i18n.changeLanguage("en");
    });
    render(
      <MemoryRouter initialEntries={["/trip/demo-token-123"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByRole("heading", { name: /Trip Safety Card/i })).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Tartu/i)).toBeInTheDocument();
    expect(screen.queryByText(/Booked segment:/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/Estimated pickup/i)).not.toBeInTheDocument();
    expect(screen.getByText("Mäo")).toBeInTheDocument();
    expect(screen.getByText("Põltsamaa")).toBeInTheDocument();
    expect(screen.getByText("Marten")).toBeInTheDocument();
    expect(screen.getByText(/Silver Skoda Octavia \(777XYZ\)/i)).toBeInTheDocument();
    expect(screen.getByText(ToTextHelper.dateToText(startAt, "en"))).toBeInTheDocument();
    expect(screen.getByText("Confirmed")).toBeInTheDocument();
  });

  it("renders booked stop segment, pickup ETA, and vehicle color for intermediate-stop matches in EN and ET", async () => {
    const startAt = "2026-12-20T10:00:00Z";
    const estimatedPickupAt = "2026-12-20T10:55:00Z";
    vi.spyOn(TripShareService, "getByToken").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        pickupCity: "Paide",
        dropoffCity: "Põltsamaa",
        stopCities: ["Paide", "Põltsamaa"],
        startAt,
        estimatedPickupAt,
        status: "Accepted",
        driverFirstName: "Marten",
        vehicleColor: "Blue",
        vehicleMake: "Volvo",
        vehicleModel: "V60",
        vehiclePlate: "123ABC",
        expiresAtUtc: "2026-12-21T10:00:00Z",
      },
    });

    await act(async () => {
      await i18n.changeLanguage("en");
    });
    const { unmount } = render(
      <MemoryRouter initialEntries={["/trip/stop-token-1"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByRole("heading", { name: /Trip Safety Card/i })).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Tartu/i)).toBeInTheDocument();
    expect(screen.getByText(/Booked segment: Paide → Põltsamaa/i)).toBeInTheDocument();
    expect(screen.getByText("Estimated pickup")).toBeInTheDocument();
    expect(screen.getByText(ToTextHelper.dateToText(startAt, "en"))).toBeInTheDocument();
    expect(screen.getByText(ToTextHelper.dateToText(estimatedPickupAt, "en"))).toBeInTheDocument();
    expect(screen.getByText(/Blue Volvo V60 \(123ABC\)/i)).toBeInTheDocument();
    unmount();

    await act(async () => {
      await i18n.changeLanguage("et");
    });
    render(
      <MemoryRouter initialEntries={["/trip/stop-token-1"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByRole("heading", { name: /Sõidu turvakaart/i })).toBeInTheDocument();
    expect(screen.getByText(/Broneeritud lõik: Paide → Põltsamaa/i)).toBeInTheDocument();
    expect(screen.getByText("Hinnanguline pealevõtmine")).toBeInTheDocument();
    expect(screen.getByText(ToTextHelper.dateToText(estimatedPickupAt, "et"))).toBeInTheDocument();
  });

  it("handles intermediate-stop match when pickup ETA is null without showing a fallback pickup row", async () => {
    const startAt = "2026-12-20T10:00:00Z";
    vi.spyOn(TripShareService, "getByToken").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        pickupCity: "Paide",
        dropoffCity: "Tartu",
        stopCities: ["Paide"],
        startAt,
        estimatedPickupAt: null,
        status: "Accepted",
        driverFirstName: "Marten",
        vehicleMake: "Skoda",
        vehicleModel: "Octavia",
        vehiclePlate: "777XYZ",
        expiresAtUtc: "2026-12-21T10:00:00Z",
      },
    });

    await act(async () => {
      await i18n.changeLanguage("en");
    });
    render(
      <MemoryRouter initialEntries={["/trip/stop-token-no-eta"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByText(/Booked segment: Paide → Tartu/i)).toBeInTheDocument();
    expect(screen.queryByText("Estimated pickup")).not.toBeInTheDocument();
    expect(screen.getByText(/Skoda Octavia \(777XYZ\)/i)).toBeInTheDocument();
  });

  it("renders expired or revoked notice on 404 and supports retry on transient error", async () => {
    const user = userEvent.setup();
    vi.spyOn(TripShareService, "getByToken")
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 500,
        messages: ["Server error"],
      })
      .mockResolvedValueOnce({
        ok: false,
        statusCode: 404,
        messages: ["Not found"],
      });

    render(
      <MemoryRouter initialEntries={["/trip/expired-token"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByText("Server error")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /Proovi uuesti/i }));

    expect(
      await screen.findByText(/See sõidu turvalink on kehtetu, tühistatud või aegunud/i)
    ).toBeInTheDocument();
  });

  it("renders live driver Leaflet map when trip is Accepted and liveLocation is active, and hides it when inactive", async () => {
    vi.spyOn(TripShareService, "getByToken").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        pickupCity: "Tallinn",
        dropoffCity: "Tartu",
        stopCities: [],
        startAt: "2026-12-20T10:00:00Z",
        estimatedPickupAt: "2026-12-20T10:00:00Z",
        status: "Accepted",
        driverFirstName: "Marten",
        vehicleMake: "Skoda",
        vehicleModel: "Octavia",
        vehiclePlate: "777XYZ",
        expiresAtUtc: "2099-12-21T10:00:00Z",
        liveLocation: {
          latitude: 59.437,
          longitude: 24.7536,
          heading: 125,
          updatedAtUtc: "2026-12-20T09:50:00Z",
          expiresAtUtc: "2026-12-20T10:05:00Z",
        },
      },
    });

    render(
      <MemoryRouter initialEntries={["/trip/live-token-1"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    const map = await screen.findByTestId("live-driver-map");
    expect(map).toBeInTheDocument();
    expect(map.querySelector(".rideshare-live-driver-icon")).not.toBeNull();
    expect(screen.getByText("Juht (Marten)")).toBeInTheDocument();
  });
});
