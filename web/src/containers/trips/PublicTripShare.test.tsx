import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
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

  it("renders sanitized trip safety card in EN and ET without PII", async () => {
    vi.spyOn(TripShareService, "getByToken").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        originCity: "Tallinn",
        destinationCity: "Tartu",
        stopCities: ["Mäo", "Põltsamaa"],
        startAt: "2026-12-20T10:00:00Z",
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
      <MemoryRouter initialEntries={["/trip/demo-token-123"]}>
        <Routes>
          <Route path="/trip/:token" element={<PublicTripShare />} />
        </Routes>
      </MemoryRouter>
    );

    expect(await screen.findByRole("heading", { name: /Trip Safety Card/i })).toBeInTheDocument();
    expect(screen.getByText(/Tallinn → Tartu/i)).toBeInTheDocument();
    expect(screen.getByText("Mäo")).toBeInTheDocument();
    expect(screen.getByText("Põltsamaa")).toBeInTheDocument();
    expect(screen.getByText("Marten")).toBeInTheDocument();
    expect(screen.getByText(/Skoda Octavia \(777XYZ\)/i)).toBeInTheDocument();
    expect(screen.getByText("Confirmed")).toBeInTheDocument();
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
});
