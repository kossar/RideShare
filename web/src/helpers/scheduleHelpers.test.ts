import { describe, expect, it } from "vitest";
import {
  formatScheduleVehicle,
  isRideInProgress,
  prioritizeConfirmedRides,
  selectHighlightedRide,
} from "./scheduleHelpers";

describe("scheduleHelpers", () => {
  const now = Date.parse("2026-12-16T12:00:00Z");

  it("treats only departed Accepted rides as in progress", () => {
    expect(isRideInProgress({ status: "Accepted", startAt: "2026-12-16T10:00:00Z" }, now)).toBe(
      true
    );
    expect(isRideInProgress({ status: "Accepted", startAt: "2026-12-16T12:00:00Z" }, now)).toBe(
      true
    );
    expect(isRideInProgress({ status: "Accepted", startAt: "2026-12-16T13:00:00Z" }, now)).toBe(
      false
    );
    expect(isRideInProgress({ status: "Submitted", startAt: "2026-12-16T10:00:00Z" }, now)).toBe(
      false
    );
    expect(isRideInProgress({ status: "Completed", startAt: "2026-12-16T10:00:00Z" }, now)).toBe(
      false
    );
    expect(isRideInProgress({ status: "Accepted", startAt: null }, now)).toBe(false);
    expect(isRideInProgress({ status: "Accepted", startAt: "not-a-date" }, now)).toBe(false);
  });

  it("orders confirmed rides first while keeping chronological order within groups", () => {
    const items = [
      { id: "open-1", status: "Open" },
      { id: "sub-1", status: "Submitted" },
      { id: "acc-1", status: "Accepted" },
      { id: "open-2", status: "Open" },
      { id: "acc-2", status: "Accepted" },
    ];
    expect(prioritizeConfirmedRides(items).map((i) => i.id)).toEqual([
      "acc-1",
      "acc-2",
      "open-1",
      "sub-1",
      "open-2",
    ]);
    expect(selectHighlightedRide(items)?.id).toBe("acc-1");
  });

  it("falls back to the first item when there is no confirmed ride, or null when empty", () => {
    expect(selectHighlightedRide([{ id: "open-1", status: "Open" }])?.id).toBe("open-1");
    expect(selectHighlightedRide([])).toBeNull();
  });

  it("formats vehicle description with plate", () => {
    expect(
      formatScheduleVehicle({
        vehicle: { id: "v1", make: "Skoda", model: "Octavia", color: "Blue", number: "123ABC" },
      })
    ).toBe("Blue Skoda Octavia (123ABC)");
    expect(formatScheduleVehicle({ vehicle: { id: "v1", number: "123ABC" } })).toBe("123ABC");
    expect(formatScheduleVehicle({ vehicle: null })).toBeNull();
  });
});
