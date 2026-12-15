import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import StopLocationsEditor from "./StopLocationsEditor";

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
