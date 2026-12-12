import type { CreateSavedAlertRequest } from "../api/types";
import type { AdFilterState } from "../components/ads/AdFilterBar";
import { findCityNameByCoords } from "./estonianCities";

type LuggageValue = NonNullable<CreateSavedAlertRequest["luggageSize"]>;

const VALID_LUGGAGE_VALUES: readonly LuggageValue[] = ["None", "Small", "Medium", "Large"];

export function parseNullableTriStateBool(raw?: string | null): boolean | null {
  if (raw === "true") return true;
  if (raw === "false") return false;
  return null;
}

export function parseNullableLuggageSize(raw?: string | null): LuggageValue | null {
  const trimmed = raw?.trim();
  if (!trimmed) return null;
  const match = VALID_LUGGAGE_VALUES.find((v) => v.toLowerCase() === trimmed.toLowerCase());
  return match ?? null;
}

export function resolveCityFromFiltersOrCoords(
  cityText: string,
  latStr?: string,
  lngStr?: string,
  cachedCity?: string
): string {
  if (cityText.trim()) return cityText.trim();
  const lat = latStr?.trim() ?? "";
  const lng = lngStr?.trim() ?? "";
  if (!lat || !lng) return "";
  return cachedCity || findCityNameByCoords(lat, lng) || "";
}

export function buildCreateAlertPayloadFromFilters(
  filters: AdFilterState,
  adType: "Need" | "Offer",
  originCityOverride?: string,
  destinationCityOverride?: string
): CreateSavedAlertRequest {
  const originCity =
    originCityOverride !== undefined
      ? originCityOverride
      : resolveCityFromFiltersOrCoords(filters.originCity, filters.originLat, filters.originLng);
  const destinationCity =
    destinationCityOverride !== undefined
      ? destinationCityOverride
      : resolveCityFromFiltersOrCoords(filters.destinationCity, filters.destLat, filters.destLng);

  const rawPrice = filters.maxPrice.trim();
  const parsedPrice = rawPrice ? Number(rawPrice) : null;
  const rawSeats = filters.minSeats.trim();
  const parsedSeats = rawSeats ? Number.parseInt(rawSeats, 10) : null;

  return {
    adType,
    originCity: originCity || null,
    destinationCity: destinationCity || null,
    fromDate: filters.fromDate.trim() || null,
    toDate: filters.toDate.trim() || null,
    maxPrice: parsedPrice !== null && Number.isFinite(parsedPrice) ? parsedPrice : null,
    minSeats: parsedSeats !== null && Number.isFinite(parsedSeats) ? parsedSeats : null,
    luggageSize: parseNullableLuggageSize(filters.luggageSize),
    petsAllowed: parseNullableTriStateBool(filters.petsAllowed),
    smokingAllowed: parseNullableTriStateBool(filters.smokingAllowed),
    flexiblePickup: parseNullableTriStateBool(filters.flexiblePickup),
  };
}
