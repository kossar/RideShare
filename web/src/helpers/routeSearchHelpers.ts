import type { GeocodeSuggestionModel } from "../api/types";
import { areCoordinatesIdentical } from "./adWizardHelpers";
import { ESTONIAN_CITIES, findCityNameByCoords } from "./estonianCities";

export const QUICK_CITY_PRESETS = ESTONIAN_CITIES.slice(0, 8);
const MAX_CITY_FILTER_LENGTH = 128;

export interface RouteEndpointFields {
  originCity: string;
  destinationCity: string;
  originLat?: string;
  originLng?: string;
  destLat?: string;
  destLng?: string;
}

export interface RouteCoordLabelEntry {
  label: string;
  city: string;
}

export function extractCityFromSuggestion(suggestion: GeocodeSuggestionModel): string {
  const raw =
    suggestion.city?.trim() ||
    suggestion.address?.trim() ||
    suggestion.displayName?.split(",")[0]?.trim() ||
    "";
  return raw.slice(0, MAX_CITY_FILTER_LENGTH);
}

export function resolveRouteCoordLabel(
  latStr: string | undefined,
  lngStr: string | undefined,
  cityFallback: string | undefined,
  labelCache: ReadonlyMap<string, RouteCoordLabelEntry>
): string {
  const lat = latStr?.trim() ?? "";
  const lng = lngStr?.trim() ?? "";
  if (!lat || !lng) return "";
  return (
    labelCache.get(`${lat},${lng}`)?.label ||
    cityFallback?.trim() ||
    findCityNameByCoords(lat, lng) ||
    `${lat}, ${lng}`
  );
}

export function applyRouteTextChange<T extends RouteEndpointFields>(
  prev: T,
  side: "origin" | "dest",
  nextText: string
): T {
  if (side === "origin") {
    return {
      ...prev,
      originCity: nextText,
      originLat: "",
      originLng: "",
    };
  }
  return {
    ...prev,
    destinationCity: nextText,
    destLat: "",
    destLng: "",
  };
}

export function applyRouteSuggestion<T extends RouteEndpointFields>(
  prev: T,
  side: "origin" | "dest",
  suggestion: GeocodeSuggestionModel,
  labelCache: Map<string, RouteCoordLabelEntry>
): { next: T; label: string } | null {
  if (suggestion.latitude == null || suggestion.longitude == null) {
    return null;
  }
  const lat = String(suggestion.latitude);
  const lng = String(suggestion.longitude);
  const label =
    suggestion.displayName?.trim() ||
    suggestion.city?.trim() ||
    suggestion.address?.trim() ||
    `${lat}, ${lng}`;
  const city = extractCityFromSuggestion(suggestion);
  labelCache.set(`${lat},${lng}`, { label, city });

  if (side === "origin") {
    return {
      next: { ...prev, originCity: city, originLat: lat, originLng: lng },
      label,
    };
  }
  return {
    next: { ...prev, destinationCity: city, destLat: lat, destLng: lng },
    label,
  };
}

export function toggleRouteCityPreset<T extends RouteEndpointFields>(
  prev: T,
  side: "origin" | "dest",
  cityName: string,
  labelCache: Map<string, RouteCoordLabelEntry>
): { next: T; label: string } {
  const found = ESTONIAN_CITIES.find((c) => c.name === cityName);
  const currentLat = side === "origin" ? (prev.originLat ?? "") : (prev.destLat ?? "");
  const currentLng = side === "origin" ? (prev.originLng ?? "") : (prev.destLng ?? "");
  const currentlySelected = findCityNameByCoords(currentLat, currentLng) === cityName;

  if (currentlySelected || !found) {
    if (side === "origin") {
      return {
        next: { ...prev, originCity: "", originLat: "", originLng: "" },
        label: "",
      };
    }
    return {
      next: { ...prev, destinationCity: "", destLat: "", destLng: "" },
      label: "",
    };
  }

  const lat = String(found.lat);
  const lng = String(found.lng);
  labelCache.set(`${lat},${lng}`, { label: found.name, city: found.name });

  if (side === "origin") {
    return {
      next: { ...prev, originCity: found.name, originLat: lat, originLng: lng },
      label: found.name,
    };
  }
  return {
    next: { ...prev, destinationCity: found.name, destLat: lat, destLng: lng },
    label: found.name,
  };
}

export function swapRouteEndpoints<T extends RouteEndpointFields>(prev: T): T {
  return {
    ...prev,
    originCity: prev.destinationCity,
    destinationCity: prev.originCity,
    originLat: prev.destLat ?? "",
    originLng: prev.destLng ?? "",
    destLat: prev.originLat ?? "",
    destLng: prev.originLng ?? "",
  };
}

export function areRouteCoordinatesIdentical(
  originLat?: string,
  originLng?: string,
  destLat?: string,
  destLng?: string
): boolean {
  const oLatStr = originLat?.trim() ?? "";
  const oLngStr = originLng?.trim() ?? "";
  const dLatStr = destLat?.trim() ?? "";
  const dLngStr = destLng?.trim() ?? "";
  if (!oLatStr || !oLngStr || !dLatStr || !dLngStr) {
    return false;
  }

  const oLat = Number(oLatStr);
  const oLng = Number(oLngStr);
  const dLat = Number(dLatStr);
  const dLng = Number(dLngStr);
  return areCoordinatesIdentical(oLat, oLng, dLat, dLng);
}

export function hasIdenticalRouteEndpoints(route: RouteEndpointFields): boolean {
  const originCity = route.originCity.trim().toLowerCase();
  const destCity = route.destinationCity.trim().toLowerCase();
  if (originCity && destCity && originCity === destCity) {
    return true;
  }

  return areRouteCoordinatesIdentical(
    route.originLat,
    route.originLng,
    route.destLat,
    route.destLng
  );
}
