import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppThemeProvider } from "../../context/ThemeContext";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import {
  buildAdListEndpoint,
  parseAdFiltersFromSearchParams,
  toAdSearchParams,
} from "../ads/AdFilterBar";
import RideMapView from "./RideMapView";

describe("RideMapView and corridor filter URL sync", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("renders map region and shows hint when no rides have coordinates", () => {
    render(
      <AppThemeProvider>
        <RideMapView items={[]} selectedAdId={null} onSelectAd={vi.fn()} />
      </AppThemeProvider>
    );

    expect(screen.getByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();
    expect(
      screen.getByText("Kaardil kuvatakse sõidud, millel on salvestatud koordinaadid.")
    ).toBeInTheDocument();
  });

  it("hides empty-coordinates hint when plotted rides or corridor are present", () => {
    const ride: ITransportAdListItem = {
      id: "ride-1",
      startLocationCity: "Paide",
      destinationLocationCity: "Põltsamaa",
      startLatitude: 58.8856,
      startLongitude: 25.5572,
      destinationLatitude: 58.6525,
      destinationLongitude: 25.9706,
      personSeatCount: 2,
      price: 6,
      isTransportNeed: false,
      startAt: new Date("2026-12-10T10:00:00Z"),
      createdAt: new Date("2026-12-05T08:00:00Z"),
    };

    render(
      <AppThemeProvider>
        <RideMapView
          items={[ride]}
          selectedAdId="ride-1"
          onSelectAd={vi.fn()}
          corridor={{
            originLat: 59.437,
            originLng: 24.7536,
            destLat: 58.378,
            destLng: 26.729,
          }}
        />
      </AppThemeProvider>
    );

    expect(screen.getByRole("region", { name: "Sõitude kaart" })).toBeInTheDocument();
    expect(
      screen.queryByText("Kaardil kuvatakse sõidud, millel on salvestatud koordinaadid.")
    ).not.toBeInTheDocument();
  });

  it("round-trips corridor filter parameters through URLSearchParams and API endpoint", () => {
    const params = new URLSearchParams(
      "originLat=59.437&originLng=24.7536&destLat=58.378&destLng=26.729&maxDetourKm=30"
    );
    const parsed = parseAdFiltersFromSearchParams(params);
    expect(parsed.originLat).toBe("59.437");
    expect(parsed.destLng).toBe("26.729");
    expect(parsed.maxDetourKm).toBe("30");

    const serialized = toAdSearchParams(parsed);
    expect(serialized.get("originLat")).toBe("59.437");
    expect(serialized.get("destLat")).toBe("58.378");
    expect(serialized.get("maxDetourKm")).toBe("30");

    const endpoint = buildAdListEndpoint("TransportOffers", parsed, 10);
    expect(endpoint).toContain("originLat=59.437");
    expect(endpoint).toContain("originLng=24.7536");
    expect(endpoint).toContain("destLat=58.378");
    expect(endpoint).toContain("destLng=26.729");
    expect(endpoint).toContain("maxDetourKm=30");
  });
});
