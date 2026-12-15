import type {
  CreateUpdateLocationModel,
  LocationModel,
  MaskedLocationModel,
  StopLocationModel,
  TransportAdListModel,
} from "../api/types";
import type { LocationDraft, StopLocationDraft } from "../types/adWizardTypes";

export type DepartureTimePreset = "todayEvening" | "tomorrowMorning" | "thisFriday";

/**
 * Parses a controlled numeric input string into a finite number, returning undefined for empty or invalid values.
 */
export function parseOptionalNumberInput(raw: string): number | undefined {
  if (raw.trim() === "") {
    return undefined;
  }
  const parsed = Number(raw);
  return Number.isFinite(parsed) ? parsed : undefined;
}

/**
 * Converts a saved API location DTO into an editable wizard LocationDraft.
 */
export function toLocationDraft(
  location: LocationModel | MaskedLocationModel | CreateUpdateLocationModel
): LocationDraft {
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
export function formatLocationLabel(location: {
  city?: string | null;
  address?: string | null;
}): string {
  return [location.city, location.address].filter((v) => Boolean(v?.trim())).join(", ");
}

/**
 * Normalizes a saved location into a deduplication key so identical addresses
 * are not shown twice or picked as both origin and destination.
 */
export function getLocationDedupeKey(
  location: Pick<
    LocationModel | MaskedLocationModel | CreateUpdateLocationModel,
    "city" | "address" | "country"
  >
): string {
  const city = (location.city ?? "").trim().toLowerCase();
  const address = (location.address ?? "").trim().toLowerCase();
  const country = (location.country ?? "").trim().toLowerCase();
  return `${city}|${address}|${country}`;
}

/**
 * Deduplicates saved locations by normalized address, preserving order and
 * preferring any entry matching preferredId.
 */
export function deduplicateSavedLocations(
  locations: LocationModel[],
  preferredId?: string
): LocationModel[] {
  const indexByKey = new Map<string, number>();
  const result: LocationModel[] = [];

  for (const loc of locations) {
    if (!loc.id) continue;
    const key = getLocationDedupeKey(loc);
    const existingIndex = indexByKey.get(key);
    if (existingIndex === undefined) {
      indexByKey.set(key, result.length);
      result.push(loc);
    } else if (preferredId && loc.id === preferredId) {
      result[existingIndex] = loc;
    }
  }

  return result;
}

/**
 * Formats a concise vehicle title including optional color, make, and model (without plate).
 */
export function formatVehicleTitle(
  vehicle?: {
    color?: string | null;
    make?: string | null;
    model?: string | null;
  } | null
): string {
  if (!vehicle) return "";
  return [vehicle.color, vehicle.make, vehicle.model]
    .map((part) => part?.trim())
    .filter((part): part is string => Boolean(part))
    .join(" ");
}

/**
 * Resolves location IDs for a return-trip payload by reusing either the user's
 * selected saved location IDs or (when saved to profile) the IDs created for the outbound listing.
 */
export function resolveReturnLocationIds(
  selectedStartLocationId: string,
  selectedDestLocationId: string,
  createdOutbound: {
    startLocationId?: string | null;
    destinationLocationId?: string | null;
    startLocation?: { id?: string | null } | null;
    destinationLocation?: { id?: string | null } | null;
  },
  options?: {
    startSavedToProfile?: boolean;
    destSavedToProfile?: boolean;
  }
): { startLocationId: string | null; destinationLocationId: string | null } {
  const canReuseOutboundStart =
    Boolean(selectedStartLocationId) || (options ? Boolean(options.startSavedToProfile) : true);
  const canReuseOutboundDest =
    Boolean(selectedDestLocationId) || (options ? Boolean(options.destSavedToProfile) : true);

  const outboundStartId = canReuseOutboundStart
    ? selectedStartLocationId ||
      createdOutbound.startLocationId ||
      createdOutbound.startLocation?.id ||
      null
    : null;
  const outboundDestId = canReuseOutboundDest
    ? selectedDestLocationId ||
      createdOutbound.destinationLocationId ||
      createdOutbound.destinationLocation?.id ||
      null
    : null;

  return {
    startLocationId: outboundDestId,
    destinationLocationId: outboundStartId,
  };
}

/**
 * Ranks saved locations by frequency in the user's recent listings, preserving
 * backend recency order (CreatedAt descending) as a tie-breaker.
 */
export function rankSavedLocations(
  savedLocations: LocationModel[],
  recentAds: TransportAdListModel[] = []
): LocationModel[] {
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
export function pickDefaultSavedLocations(rankedLocations: LocationModel[]): {
  start?: LocationModel;
  destination?: LocationModel;
} {
  const withIds = rankedLocations.filter((loc) => Boolean(loc.id));
  const start = withIds[0];
  if (!start) {
    return {};
  }
  const startKey = getLocationDedupeKey(start);
  const destination = withIds.find(
    (loc) => loc.id !== start.id && getLocationDedupeKey(loc) !== startKey
  );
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

/**
 * Converts wizard/edit StopLocationDraft entries into ordered API StopLocationModel payloads.
 */
export function toStopLocationPayloads(stops: StopLocationDraft[]): StopLocationModel[] {
  return stops
    .filter((s) => Boolean(s.city.trim()))
    .map((s, index) => ({
      id: s.id || undefined,
      orderIndex: index,
      city: s.city.trim(),
      address: s.address.trim() || null,
      latitude: s.latitude ?? null,
      longitude: s.longitude ?? null,
      estimatedOffsetMinutes:
        typeof s.estimatedOffsetMinutes === "number" && Number.isFinite(s.estimatedOffsetMinutes)
          ? s.estimatedOffsetMinutes
          : null,
      priceFromStart:
        typeof s.priceFromStart === "number" && Number.isFinite(s.priceFromStart)
          ? s.priceFromStart
          : null,
    }));
}

/**
 * Reverses intermediate stops for a return trip, clearing departure time offsets and cumulative fares.
 */
export function reverseStopLocations(stops: StopLocationDraft[]): StopLocationDraft[] {
  return [...stops].reverse().map((s) => ({
    ...s,
    estimatedOffsetMinutes: null,
    priceFromStart: null,
  }));
}

const COORDINATE_MATCH_EPSILON = 1e-6;

/**
 * Checks whether two optional coordinate pairs represent the same geographic point.
 */
export function areCoordinatesIdentical(
  lat1?: number | null,
  lng1?: number | null,
  lat2?: number | null,
  lng2?: number | null
): boolean {
  if (
    typeof lat1 !== "number" ||
    typeof lng1 !== "number" ||
    typeof lat2 !== "number" ||
    typeof lng2 !== "number" ||
    !Number.isFinite(lat1) ||
    !Number.isFinite(lng1) ||
    !Number.isFinite(lat2) ||
    !Number.isFinite(lng2)
  ) {
    return false;
  }

  return (
    Math.abs(lat1 - lat2) < COORDINATE_MATCH_EPSILON &&
    Math.abs(lng1 - lng2) < COORDINATE_MATCH_EPSILON
  );
}

/**
 * Checks whether wizard start and destination locations represent the same place
 * by saved location ID, coordinates, or normalized country/city/address.
 */
export function areWizardLocationsIdentical(
  start: LocationDraft,
  destination: LocationDraft,
  startLocationId?: string | null,
  destinationLocationId?: string | null,
  defaultCountry = "Estonia"
): boolean {
  const normalizedStartId = startLocationId?.trim();
  const normalizedDestId = destinationLocationId?.trim();
  if (normalizedStartId && normalizedDestId && normalizedStartId === normalizedDestId) {
    return true;
  }

  if (
    areCoordinatesIdentical(
      start.latitude,
      start.longitude,
      destination.latitude,
      destination.longitude
    )
  ) {
    return true;
  }

  const startCountry = (start.country?.trim() || defaultCountry).toLowerCase();
  const destCountry = (destination.country?.trim() || defaultCountry).toLowerCase();
  const startCity = start.city.trim().toLowerCase();
  const destCity = destination.city.trim().toLowerCase();
  const startAddress = start.address.trim().toLowerCase();
  const destAddress = destination.address.trim().toLowerCase();

  if (!startCity || !destCity || !startAddress || !destAddress) {
    return false;
  }

  return startCountry === destCountry && startCity === destCity && startAddress === destAddress;
}
