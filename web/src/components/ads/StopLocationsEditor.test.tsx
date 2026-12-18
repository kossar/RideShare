import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { BaseService } from "../../services/BaseService";
import type { StopLocationDraft } from "../../types/adWizardTypes";
import StopLocationsEditor from "./StopLocationsEditor";

const StatefulStopLocationsEditor = ({ initialStops }: { initialStops: StopLocationDraft[] }) => {
  const [stops, setStops] = useState<StopLocationDraft[]>(initialStops);
  return <StopLocationsEditor stops={stops} onChange={setStops} />;
};

describe("StopLocationsEditor booking guardrails", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("disables deletion and swapping between booked stops while allowing unbooked stop moves", () => {
    const onChange = vi.fn();
    const stops = [
      { id: "stop-a", city: "Kose", address: "Kesk 1" },
      { id: "stop-u", city: "Mäo", address: "Tee 2" },
      { id: "stop-b", city: "Paide", address: "Keskväljak 3" },
    ];

    render(
      <StopLocationsEditor stops={stops} bookedStopIds={["stop-a", "stop-b"]} onChange={onChange} />
    );

    expect(screen.getAllByText(/Broneeringuga lukustatud/i)).toHaveLength(2);

    const removeButtons = screen.getAllByRole("button", { name: /Eemalda peatus/i });
    expect(removeButtons[0]).toBeDisabled();
    expect(removeButtons[1]).toBeEnabled();
    expect(removeButtons[2]).toBeDisabled();

    // Moving unbooked Mäo up swaps with Kose (relative order of stop-a before stop-b is preserved)
    const moveUpButtons = screen.getAllByRole("button", { name: /Liiguta peatus üles/i });
    expect(moveUpButtons[1]).toBeEnabled();
    fireEvent.click(moveUpButtons[1]);
    expect(onChange).toHaveBeenCalledWith([
      { id: "stop-u", city: "Mäo", address: "Tee 2" },
      { id: "stop-a", city: "Kose", address: "Kesk 1" },
      { id: "stop-b", city: "Paide", address: "Keskväljak 3" },
    ]);
  });

  it("prevents adjacent booked stops from swapping past each other", () => {
    const onChange = vi.fn();
    const stops = [
      { id: "stop-a", city: "Kose", address: "Kesk 1" },
      { id: "stop-b", city: "Paide", address: "Keskväljak 3" },
    ];

    render(
      <StopLocationsEditor stops={stops} bookedStopIds={["stop-a", "stop-b"]} onChange={onChange} />
    );

    const moveDownButtons = screen.getAllByRole("button", { name: /Liiguta peatus alla/i });
    const moveUpButtons = screen.getAllByRole("button", { name: /Liiguta peatus üles/i });

    expect(moveDownButtons[0]).toBeDisabled();
    expect(moveUpButtons[1]).toBeDisabled();
    expect(onChange).not.toHaveBeenCalled();
  });

  it("renders listError helper text when provided", () => {
    render(
      <StopLocationsEditor
        stops={[{ id: "stop-a", city: "Kose", address: "Kesk 1" }]}
        bookedStopIds={["stop-a"]}
        listError="Aktiivsete broneeringutega vahepeatusi ei saa eemaldada."
        onChange={vi.fn()}
      />
    );

    expect(
      screen.getByText("Aktiivsete broneeringutega vahepeatusi ei saa eemaldada.")
    ).toBeInTheDocument();
  });
});

describe("StopLocationsEditor unsaved stop autocomplete state", () => {
  afterEach(() => {
    cleanup();
    vi.restoreAllMocks();
  });

  it("preserves each unsaved stop's LocationAutocomplete text alongside city and address when reordering", () => {
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <StatefulStopLocationsEditor
        initialStops={[
          { city: "Kose", address: "Kesk 1" },
          { city: "Mäo", address: "Tee 2" },
          { city: "Paide", address: "Keskväljak 3" },
        ]}
      />
    );

    const searchInputs = () => screen.getAllByRole("combobox");
    const cityInputs = () => screen.getAllByLabelText(/Linn/i);
    const addressInputs = () => screen.getAllByLabelText(/Tänav \/ peatus/i);

    fireEvent.change(searchInputs()[0], { target: { value: "Kose bussijaam" } });
    fireEvent.change(searchInputs()[1], { target: { value: "Mäo reisiterminal" } });
    fireEvent.change(searchInputs()[2], { target: { value: "Paide keskväljak" } });

    // Move first stop down (swaps index 0 and 1)
    fireEvent.click(screen.getAllByRole("button", { name: /Liiguta peatus alla/i })[0]);

    expect(searchInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo reisiterminal",
      "Kose bussijaam",
      "Paide keskväljak",
    ]);
    expect(cityInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo",
      "Kose",
      "Paide",
    ]);
    expect(addressInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Tee 2",
      "Kesk 1",
      "Keskväljak 3",
    ]);

    // Move third stop up (swaps index 2 and 1)
    fireEvent.click(screen.getAllByRole("button", { name: /Liiguta peatus üles/i })[2]);

    expect(searchInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo reisiterminal",
      "Paide keskväljak",
      "Kose bussijaam",
    ]);
    expect(cityInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo",
      "Paide",
      "Kose",
    ]);
    expect(addressInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Tee 2",
      "Keskväljak 3",
      "Kesk 1",
    ]);
  });

  it("discards removed unsaved stop's LocationAutocomplete text and preserves remaining rows", () => {
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <StatefulStopLocationsEditor
        initialStops={[
          { city: "Kose", address: "Kesk 1" },
          { city: "Mäo", address: "Tee 2" },
          { city: "Paide", address: "Keskväljak 3" },
        ]}
      />
    );

    const searchInputs = () => screen.getAllByRole("combobox");
    const cityInputs = () => screen.getAllByLabelText(/Linn/i);
    const addressInputs = () => screen.getAllByLabelText(/Tänav \/ peatus/i);

    fireEvent.change(searchInputs()[0], { target: { value: "Kose bussijaam" } });
    fireEvent.change(searchInputs()[1], { target: { value: "Mäo reisiterminal" } });
    fireEvent.change(searchInputs()[2], { target: { value: "Paide keskväljak" } });

    // Remove the first unsaved stop
    fireEvent.click(screen.getAllByRole("button", { name: /Eemalda peatus/i })[0]);

    expect(searchInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo reisiterminal",
      "Paide keskväljak",
    ]);
    expect(cityInputs().map((el) => (el as HTMLInputElement).value)).toEqual(["Mäo", "Paide"]);
    expect(addressInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Tee 2",
      "Keskväljak 3",
    ]);

    // Adding a new stop starts with empty autocomplete text while preserving existing rows
    fireEvent.click(screen.getByRole("button", { name: /Lisa peatus/i }));

    expect(searchInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Mäo reisiterminal",
      "Paide keskväljak",
      "",
    ]);
    expect(cityInputs().map((el) => (el as HTMLInputElement).value)).toEqual(["Mäo", "Paide", ""]);
    expect(addressInputs().map((el) => (el as HTMLInputElement).value)).toEqual([
      "Tee 2",
      "Keskväljak 3",
      "",
    ]);
  });
});
