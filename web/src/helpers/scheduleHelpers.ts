import type { ScheduleItemModel } from "../api/types";
import { formatVehicleTitle } from "./adWizardHelpers";

/** Formats "Color Make Model (PLATE)" for a schedule item's vehicle, or null when unknown. */
export function formatScheduleVehicle(item: Pick<ScheduleItemModel, "vehicle">): string | null {
  if (!item.vehicle) return null;
  const makeModel = formatVehicleTitle(item.vehicle);
  const plate = item.vehicle.number?.trim();
  if (!makeModel && !plate) return null;
  if (makeModel && plate) return `${makeModel} (${plate})`;
  return makeModel || plate || null;
}

/**
 * An accepted ride whose departure time has passed but which has not yet been
 * completed / reported as a no-show. The backend keeps such rides in the
 * upcoming schedule until the auto-completion grace period elapses.
 */
export function isRideInProgress(
  item: { status?: string | null; startAt?: string | null },
  nowMs: number = Date.now()
): boolean {
  if (item.status !== "Accepted" || !item.startAt) {
    return false;
  }
  const startMs = new Date(item.startAt).getTime();
  return Number.isFinite(startMs) && startMs <= nowMs;
}

/**
 * Stable ordering that lists confirmed (Accepted) rides before unconfirmed
 * Submitted / Open items while preserving the server's chronological order
 * within each group.
 */
export function prioritizeConfirmedRides<T extends { status?: string | null }>(
  items: readonly T[]
): T[] {
  const confirmed = items.filter((item) => item.status === "Accepted");
  const others = items.filter((item) => item.status !== "Accepted");
  return [...confirmed, ...others];
}

/** Picks the ride to highlight on Home: the first confirmed ride, otherwise the first item. */
export function selectHighlightedRide<T extends { status?: string | null }>(
  items: readonly T[]
): T | null {
  return prioritizeConfirmedRides(items)[0] ?? null;
}
