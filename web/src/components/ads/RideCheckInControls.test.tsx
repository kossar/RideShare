import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import RideCheckInControls, { applyRideCheckInEvent } from "./RideCheckInControls";

describe("RideCheckInControls (24h attendance confirmation & ride-day transitions)", () => {
  it("renders awaiting confirmation badges and one-tap Confirmed button during 24h-to-2h window", async () => {
    const user = userEvent.setup();
    const onCheckIn = vi.fn();

    render(
      <RideCheckInControls
        transportId="match-confirm-1"
        status="Accepted"
        canConfirmAttendance={true}
        canCheckIn={false}
        ownCheckIn={{ status: "None", delayMinutes: null, updatedAtUtc: null }}
        counterpartCheckIn={{ status: "None", delayMinutes: null, updatedAtUtc: null }}
        counterpartRole="Driver"
        onCheckIn={onCheckIn}
      />
    );

    expect(screen.getByText(/Juht: Ootab kinnitust/i)).toBeInTheDocument();
    expect(screen.getByText(/Sina: Ootab kinnitust/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Olen teel$/i })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Osalen sõidul$/i }));
    expect(onCheckIn).toHaveBeenCalledWith("match-confirm-1", "Confirmed", null);
  });

  it("displays Confirmed badge for both participants and allows transitioning to OnTheWay in the 2h check-in window", async () => {
    const user = userEvent.setup();
    const onCheckIn = vi.fn();

    render(
      <RideCheckInControls
        transportId="match-confirm-2"
        status="Accepted"
        canConfirmAttendance={true}
        canCheckIn={true}
        ownCheckIn={{
          status: "Confirmed",
          delayMinutes: null,
          updatedAtUtc: "2026-12-13T12:00:00Z",
        }}
        counterpartCheckIn={{
          status: "Confirmed",
          delayMinutes: null,
          updatedAtUtc: "2026-12-13T12:05:00Z",
        }}
        counterpartRole="Passenger"
        onCheckIn={onCheckIn}
      />
    );

    expect(screen.getByText(/Reisija: Kinnitatud/i)).toBeInTheDocument();
    expect(screen.getByText(/Sina: Kinnitatud/i)).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^Olen teel$/i }));
    expect(onCheckIn).toHaveBeenCalledWith("match-confirm-2", "OnTheWay", null);
  });

  it("applies SignalR RideCheckInUpdatedEvent with Confirmed status to the matching participant", () => {
    const item = {
      id: "match-1",
      driverCheckIn: { status: "None" as const, delayMinutes: null, updatedAtUtc: null },
      passengerCheckIn: { status: "None" as const, delayMinutes: null, updatedAtUtc: null },
    };

    const updated = applyRideCheckInEvent(item, {
      transportId: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-1",
      participantRole: "Driver",
      actorUserId: "driver-1",
      status: "Confirmed",
      delayMinutes: null,
      updatedAtUtc: "2026-12-13T12:00:00Z",
    });

    expect(updated.driverCheckIn?.status).toBe("Confirmed");
    expect(updated.passengerCheckIn?.status).toBe("None");
  });
});
