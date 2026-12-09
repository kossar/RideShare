import type { CreateUpdateLocationModel, TransportAdListModel } from "../api/types";
import type { LocationDraft } from "../types/adWizardTypes";

export type DepartureTimePreset = "todayEvening" | "tomorrowMorning" | "thisFriday";

/**
 * Converts a saved API location DTO into an editable wizard LocationDraft.
 */
export function toLocationDraft(location: CreateUpdateLocationModel): LocationDraft {
  return {
    country: location.country ?? "",
    province: location.province ?? "",
    city: location.city ?? "",
    address: location.address ?? "",
    description: location.description ?? "",
    latitude: location.latitude ?? null,
    longitude: location.longitude ?? null,
  };
}

/**
 * Builds the API location payload from a wizard LocationDraft when no saved location ID is used.
 */
export function toCreateLocationPayload(
  location: LocationDraft,
  defaultCountry: string
): CreateUpdateLocationModel {
  return {
    country: location.country || defaultCountry,
    province: location.province || null,
    city: location.city,
    address: location.address,
    description: location.description || null,
    latitude: location.latitude ?? null,
    longitude: location.longitude ?? null,
  };
}

/**
 * Checks whether a LocationDraft has any meaningful location text or coordinates.
 */
export function hasLocationInput(location: LocationDraft): boolean {
  return Boolean(
    location.city.trim() ||
    location.address.trim() ||
    location.country?.trim() ||
    location.province?.trim() ||
    location.description?.trim()
  );
}

/**
 * Formats a concise label for a saved location chip/summary.
 */
export function formatLocationLabel(location: { city?: string; address?: string }): string {
  return [location.city, location.address].filter((v) => Boolean(v?.trim())).join(", ");
}

/**
 * Ranks saved locations by frequency in the user's recent listings, preserving
 * backend recency order (CreatedAt descending) as a tie-breaker.
 */
export function rankSavedLocations(
  savedLocations: CreateUpdateLocationModel[],
  recentAds: TransportAdListModel[] = []
): CreateUpdateLocationModel[] {
  if (savedLocations.length <= 1 || recentAds.length === 0) {
    return [...savedLocations];
  }

  const cityCounts = new Map<string, number>();
  for (const ad of recentAds) {
    for (const rawCity of [ad.startLocationCity, ad.destinationLocationCity]) {
      const normalized = rawCity?.trim().toLowerCase();
      if (normalized) {
        cityCounts.set(normalized, (cityCounts.get(normalized) ?? 0) + 1);
      }
    }
  }

  return savedLocations
    .map((loc, index) => ({
      loc,
      index,
      score: cityCounts.get((loc.city ?? "").trim().toLowerCase()) ?? 0,
    }))
    .sort((a, b) => (b.score !== a.score ? b.score - a.score : a.index - a.index))
    .map((entry) => entry.loc);
}

/**
 * Picks up to two distinct default saved locations for origin and destination steps.
 */
export function pickDefaultSavedLocations(rankedLocations: CreateUpdateLocationModel[]): {
  start?: CreateUpdateLocationModel;
  destination?: CreateUpdateLocationModel;
} {
  const withIds = rankedLocations.filter((loc) => Boolean(loc.id));
  const start = withIds[0];
  if (!start) {
    return {};
  }
  const destination = withIds.find((loc) => loc.id !== start.id);
  return { start, destination };
}

/**
 * Computes a guaranteed-future Date for one of the quick departure-time presets.
 */
export function getDeparturePresetDate(preset: DepartureTimePreset, now: Date = new Date()): Date {
  if (preset === "todayEvening") {
    for (const hour of [18, 21, 23]) {
      const candidate = new Date(now);
      candidate.setHours(hour, 0, 0, 0);
      if (candidate.getTime() > now.getTime()) {
        return candidate;
      }
    }
    return new Date(now.getTime() + 30 * 60_000);
  }

  if (preset === "tomorrowMorning") {
    const candidate = new Date(now);
    candidate.setDate(candidate.getDate() + 1);
    candidate.setHours(8, 0, 0, 0);
    return candidate;
  }

  // thisFriday: upcoming Friday at 17:00 (or next Friday if today is Friday past 17:00)
  const candidate = new Date(now);
  const daysUntilFriday = (5 - now.getDay() + 7) % 7;
  candidate.setDate(candidate.getDate() + daysUntilFriday);
  candidate.setHours(17, 0, 0, 0);
  if (candidate.getTime() <= now.getTime()) {
    candidate.setDate(candidate.getDate() + 7);
  }
  return candidate;
}

/**
 * Validates the optional return-trip departure timestamp against current time and outbound departure.
 */
export function validateReturnTrip(
  enabled: boolean,
  returnStartAt: Date | null,
  outboundStartAt: Date | null,
  now: Date = new Date()
): { valid: boolean; errorKey?: string } {
  if (!enabled) {
    return { valid: true };
  }
  if (!returnStartAt || Number.isNaN(returnStartAt.getTime())) {
    return { valid: false, errorKey: "validation.returnStartAtRequired" };
  }
  if (returnStartAt.getTime() <= now.getTime()) {
    return { valid: false, errorKey: "validation.startAtFuture" };
  }
  if (outboundStartAt && !Number.isNaN(outboundStartAt.getTime())) {
    if (returnStartAt.getTime() <= outboundStartAt.getTime()) {
      return { valid: false, errorKey: "validation.returnStartAtAfterOutbound" };
    }
  }
  return { valid: true };
}
