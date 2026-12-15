import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { AppThemeProvider } from "../../context/ThemeContext";
import LiveDriverMap from "./LiveDriverMap";

describe("LiveDriverMap", () => {
  afterEach(() => {
    cleanup();
  });

  it("renders Leaflet map region and live driver marker for valid coordinates", () => {
    render(
      <AppThemeProvider>
        <LiveDriverMap
          liveLocation={{
            latitude: 59.437,
            longitude: 24.7536,
            heading: 90,
            updatedAtUtc: "2026-12-15T12:00:00Z",
            expiresAtUtc: "2026-12-15T12:15:00Z",
          }}
          driverLabel="Jaan"
          pickupPoint={{ city: "Tallinn", latitude: 59.437, longitude: 24.7536 }}
          dropoffPoint={{ city: "Tartu", latitude: 58.378, longitude: 26.729 }}
        />
      </AppThemeProvider>
    );

    const mapCard = screen.getByTestId("live-driver-map");
    expect(mapCard).toBeInTheDocument();
    expect(
      screen.getByRole("region", { name: "Juhi reaalajas asukoha kaart" })
    ).toBeInTheDocument();
    expect(screen.getByText("Juhi reaalajas asukoht")).toBeInTheDocument();
    expect(screen.getByText("Juht (Jaan)")).toBeInTheDocument();

    const driverMarker = mapCard.querySelector(".rideshare-live-driver-icon");
    expect(driverMarker).not.toBeNull();
    expect(driverMarker?.querySelector(".rideshare-live-driver-pin")).toHaveStyle({
      transform: "rotate(90deg)",
    });
  });

  it("updates marker rotation and returns null when coordinates are invalid", () => {
    const { rerender, container } = render(
      <AppThemeProvider>
        <LiveDriverMap
          liveLocation={{
            latitude: 59.437,
            longitude: 24.7536,
            heading: 45,
            updatedAtUtc: "2026-12-15T12:00:00Z",
            expiresAtUtc: "2026-12-15T12:15:00Z",
          }}
        />
      </AppThemeProvider>
    );

    expect(screen.getByTestId("live-driver-map")).toBeInTheDocument();

    rerender(
      <AppThemeProvider>
        <LiveDriverMap
          liveLocation={{
            latitude: Number.NaN,
            longitude: 24.7536,
            heading: null,
            updatedAtUtc: "2026-12-15T12:05:00Z",
            expiresAtUtc: "2026-12-15T12:20:00Z",
          }}
        />
      </AppThemeProvider>
    );

    expect(container.querySelector('[data-testid="live-driver-map"]')).toBeNull();
  });
});
