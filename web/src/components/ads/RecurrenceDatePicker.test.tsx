import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { vi } from "vitest";
import LocationCreateEdit from "../LocationCreateEdit";
import VehicleCreateEdit from "../VehicleCreateEdit";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import RecurrenceDatePicker, { MAX_ADDITIONAL_RECURRENCE_DATES } from "./RecurrenceDatePicker";

const ControlledRecurrence = ({ initialDates = [] }: { initialDates?: string[] }) => {
  const [dates, setDates] = useState<string[]>(initialDates);
  const [name, setName] = useState("");
  return (
    <RecurrenceDatePicker
      dates={dates}
      onChange={setDates}
      scheduleName={name}
      onScheduleNameChange={setName}
    />
  );
};

describe("RecurrenceDatePicker & saved resource pickers", () => {
  it("adds, removes, and enforces max occurrences on RecurrenceDatePicker", async () => {
    const user = userEvent.setup();
    render(<ControlledRecurrence />);

    const dateInput = screen.getByLabelText(/Lisakuupäev/i);
    await user.type(dateInput, "2026-12-25T10:30");
    await user.click(screen.getByRole("button", { name: /Lisa kuupäev/i }));

    expect(await screen.findByText(/Kokku 2 sõitu/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/Plaani nimi/i)).toBeInTheDocument();

    // Duplicate date is rejected
    await user.type(dateInput, "2026-12-25T10:30");
    await user.click(screen.getByRole("button", { name: /Lisa kuupäev/i }));
    expect(screen.getByText(/See kuupäev on juba lisatud/i)).toBeInTheDocument();

    // Removing the chip removes the extra date
    const deleteIcon = screen.getByTestId("CancelIcon");
    await user.click(deleteIcon);
    expect(screen.queryByText(/Kokku 2 sõitu/i)).not.toBeInTheDocument();

    // At max limit, add button is disabled
    const maxDates = Array.from({ length: MAX_ADDITIONAL_RECURRENCE_DATES }, (_, i) =>
      new Date(Date.UTC(2026, 11, i + 2, 10, 0)).toISOString()
    );
    render(<ControlledRecurrence initialDates={maxDates} />);
    const addButtons = screen.getAllByRole("button", { name: /Lisa kuupäev/i });
    expect(addButtons[addButtons.length - 1]).toBeDisabled();
  });

  it("renders saved location and vehicle pickers when saved items exist", async () => {
    const onSelectLocation = vi.fn();
    const onSelectVehicle = vi.fn();

    render(
      <>
        <LocationCreateEdit
          location={CreateInitialObjects.initLocation()}
          locationErrors={ValidationInitializer.initialLocationValidationState()}
          setLocation={vi.fn()}
          savedLocations={[{ id: "loc-1", country: "Estonia", city: "Tallinn", address: "Viru 1" }]}
          selectedLocationId=""
          onSelectSavedLocation={onSelectLocation}
        />
        <VehicleCreateEdit
          vehicle={CreateInitialObjects.initVehicle()}
          vehicleErrors={ValidationInitializer.initialVehicleValidationState()}
          setVehicle={vi.fn()}
          savedVehicles={[
            { id: "veh-1", userId: "u1", make: "Skoda", model: "Octavia", number: "123ABC" },
          ]}
          selectedVehicleId=""
          onSelectSavedVehicle={onSelectVehicle}
        />
      </>
    );

    expect(screen.getByLabelText(/Vali salvestatud aadress/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/Vali salvestatud sõiduk/i)).toBeInTheDocument();
  });
});
