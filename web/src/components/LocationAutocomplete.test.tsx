import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppContextProvider } from "../context/AppContext";
import { CreateInitialObjects } from "../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../helpers/ValidationInitializer";
import { BaseService } from "../services/BaseService";
import type { LocationDraft } from "../types/adWizardTypes";
import { createLocationSchema } from "../validation/schemas";
import LocationAutocomplete from "./LocationAutocomplete";
import LocationCreateEdit from "./LocationCreateEdit";

const LocationHarness = () => {
  const [location, setLocation] = useState<LocationDraft>(() =>
    CreateInitialObjects.initLocation()
  );
  return (
    <AppContextProvider
      value={{
        auth: { firstname: "Mari", lastname: "Maasikas", token: "fake-jwt" },
        setState: vi.fn(),
      }}
    >
      <LocationCreateEdit
        location={location}
        locationErrors={ValidationInitializer.initialLocationValidationState()}
        setLocation={setLocation}
      />
    </AppContextProvider>
  );
};

describe("LocationCreateEdit geocoding autocomplete & coordinate validation", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("populates address fields and coordinates when selecting a geocode suggestion", async () => {
    const getAllSpy = vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [
        {
          displayName: "Narva mnt 1, Tallinn, Estonia",
          country: "Estonia",
          province: "Harju",
          city: "Tallinn",
          address: "Narva mnt 1",
          latitude: 59.4372,
          longitude: 24.7574,
        },
      ],
    });

    render(<LocationHarness />);

    const searchInput = screen.getByLabelText("Otsi aadressi või linna");
    fireEvent.change(searchInput, { target: { value: "Narva mnt" } });

    await waitFor(() => {
      expect(getAllSpy).toHaveBeenCalledWith(
        "Locations/geocode?q=Narva%20mnt&limit=5",
        "fake-jwt",
        expect.any(AbortSignal)
      );
    });

    const option = await screen.findByText("Narva mnt 1, Tallinn, Estonia");
    fireEvent.click(option);

    expect(screen.getByLabelText("Riik")).toHaveValue("Estonia");
    expect(screen.getByLabelText(/Linn/)).toHaveValue("Tallinn");
    expect(screen.getByLabelText(/Aadress/)).toHaveValue("Narva mnt 1");
    expect(screen.getByText("Koordinaadid: 59.4372, 24.7574")).toBeInTheDocument();

    // Manually editing city clears stale coordinates
    fireEvent.change(screen.getByLabelText(/Linn/), { target: { value: "Tartu" } });
    expect(screen.queryByText("Koordinaadid: 59.4372, 24.7574")).not.toBeInTheDocument();
  });

  it("falls back gracefully when geocoding endpoint fails", async () => {
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: false,
      statusCode: 503,
      messages: ["Service unavailable"],
    });

    render(<LocationHarness />);

    const searchInput = screen.getByLabelText("Otsi aadressi või linna");
    fireEvent.change(searchInput, { target: { value: "Tartu" } });

    await waitFor(() => {
      expect(BaseService.getAll).toHaveBeenCalled();
    });

    // Manual input still works seamlessly
    fireEvent.change(screen.getByLabelText(/Linn/), { target: { value: "Tartu" } });
    expect(screen.getByLabelText(/Linn/)).toHaveValue("Tartu");
  });

  it("validates coordinate ranges and pair completeness in createLocationSchema", () => {
    const schema = createLocationSchema();

    expect(
      schema.safeParse({
        country: "Estonia",
        city: "Tallinn",
        address: "Narva mnt 1",
        latitude: 59.437,
        longitude: 24.7536,
      }).success
    ).toBe(true);

    expect(
      schema.safeParse({
        country: "Estonia",
        city: "Tallinn",
        address: "Narva mnt 1",
        latitude: 95,
        longitude: 24.7536,
      }).success
    ).toBe(false);

    expect(
      schema.safeParse({
        country: "Estonia",
        city: "Tallinn",
        address: "Narva mnt 1",
        latitude: 59.437,
        longitude: null,
      }).success
    ).toBe(false);
  });

  it("fetches geocode suggestions for anonymous users and supports freeSolo text editing", async () => {
    const getAllSpy = vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [
        {
          displayName: "Paide, Järva maakond, Estonia",
          country: "Estonia",
          city: "Paide",
          address: "Paide",
          latitude: 58.8856,
          longitude: 25.5572,
        },
      ],
    });
    const onInputTextChange = vi.fn();
    const onSelectSuggestion = vi.fn();

    render(
      <AppContextProvider
        value={{
          auth: { firstname: "", lastname: "", token: null },
          setState: vi.fn(),
        }}
      >
        <LocationAutocomplete
          id="anon-geo"
          freeSolo
          label="Alguskoht"
          value=""
          debounceMs={10}
          onInputTextChange={onInputTextChange}
          onSelectSuggestion={onSelectSuggestion}
        />
      </AppContextProvider>
    );

    const input = screen.getByLabelText("Alguskoht");
    fireEvent.change(input, { target: { value: "Paide" } });

    expect(onInputTextChange).toHaveBeenCalledWith("Paide");
    await waitFor(() => {
      expect(getAllSpy).toHaveBeenCalledWith(
        "Locations/geocode?q=Paide&limit=5",
        null,
        expect.any(AbortSignal)
      );
    });

    fireEvent.click(await screen.findByText("Paide, Järva maakond, Estonia"));
    expect(onSelectSuggestion).toHaveBeenCalledWith(
      expect.objectContaining({
        city: "Paide",
        latitude: 58.8856,
        longitude: 25.5572,
      })
    );
  });
});
