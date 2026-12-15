import type { MatchedStopModel, StopLocationModel } from "../api/types";
import { haversineDistanceKm } from "./routeMetrics";

export interface RouteCoordPoint {
  latitude?: number | null;
  longitude?: number | null;
}

function hasCoords(
  point?: RouteCoordPoint | null
): point is { latitude: number; longitude: number } {
  return (
    typeof point?.latitude === "number" &&
    typeof point?.longitude === "number" &&
    Number.isFinite(point.latitude) &&
    Number.isFinite(point.longitude)
  );
}

export function roundCurrency(value: number): number {
  return Math.round(value * 100) / 100;
}

/**
 * Mirrors backend MultiStopRouteHelper.ComputeCumulativePricesFromStart so segment fare previews
 * match server-side pricing to the cent.
 */
export function computeStopCumulativePrices(
  totalPrice: number,
  startCoords: RouteCoordPoint | null | undefined,
  orderedStops: ReadonlyArray<Pick<StopLocationModel, "latitude" | "longitude" | "priceFromStart">>,
  destCoords: RouteCoordPoint | null | undefined
): number[] {
  const safeTotal = Math.max(0, Number.isFinite(totalPrice) ? totalPrice : 0);
  const count = orderedStops.length;
  const prices = new Array<number>(count + 2).fill(0);
  prices[0] = 0;
  prices[count + 1] = safeTotal;

  if (count === 0) {
    return prices;
  }

  const positions = new Array<number>(count + 2).fill(0);
  let coordsValid = false;

  if (hasCoords(startCoords) && hasCoords(destCoords) && orderedStops.every((s) => hasCoords(s))) {
    const pts: Array<{ lat: number; lon: number }> = [
      { lat: startCoords.latitude, lon: startCoords.longitude },
      ...orderedStops.map((s) => ({ lat: s.latitude ?? 0, lon: s.longitude ?? 0 })),
      { lat: destCoords.latitude, lon: destCoords.longitude },
    ];
    for (let i = 1; i < pts.length; i += 1) {
      positions[i] =
        positions[i - 1] +
        haversineDistanceKm(pts[i - 1].lat, pts[i - 1].lon, pts[i].lat, pts[i].lon);
    }
    coordsValid = positions[count + 1] > 0;
  }

  if (!coordsValid) {
    for (let i = 0; i < prices.length; i += 1) {
      positions[i] = i;
    }
  }

  const isExplicit = new Array<boolean>(count + 2).fill(false);
  isExplicit[0] = true;
  isExplicit[count + 1] = true;

  let lastExplicitPrice = 0;
  for (let i = 1; i <= count; i += 1) {
    const explicit = orderedStops[i - 1].priceFromStart;
    if (typeof explicit === "number" && Number.isFinite(explicit)) {
      const clamped = Math.min(safeTotal, Math.max(lastExplicitPrice, explicit));
      prices[i] = clamped;
      isExplicit[i] = true;
      lastExplicitPrice = clamped;
    }
  }

  let prevAnchor = 0;
  for (let i = 1; i <= count + 1; i += 1) {
    if (!isExplicit[i]) continue;

    if (i - prevAnchor > 1) {
      const spanPos = positions[i] - positions[prevAnchor];
      const spanPrice = prices[i] - prices[prevAnchor];
      for (let k = prevAnchor + 1; k < i; k += 1) {
        const ratio =
          spanPos > 0
            ? (positions[k] - positions[prevAnchor]) / spanPos
            : (k - prevAnchor) / (i - prevAnchor);
        const prorated = prices[prevAnchor] + roundCurrency(spanPrice * ratio);
        prices[k] = Math.min(prices[i], Math.max(prices[k - 1], prorated));
      }
    }
    prevAnchor = i;
  }

  return prices;
}

export function computeSegmentUnitPrice(
  totalPrice: number,
  startCoords: RouteCoordPoint | null | undefined,
  orderedStops: ReadonlyArray<Pick<StopLocationModel, "latitude" | "longitude" | "priceFromStart">>,
  destCoords: RouteCoordPoint | null | undefined,
  boardIndex: number,
  alightIndex: number
): number {
  if (boardIndex === 0 && alightIndex === orderedStops.length + 1) {
    return roundCurrency(Math.max(0, totalPrice));
  }
  const cumPrices = computeStopCumulativePrices(totalPrice, startCoords, orderedStops, destCoords);
  const b = Math.max(0, Math.min(cumPrices.length - 1, boardIndex));
  const a = Math.max(0, Math.min(cumPrices.length - 1, alightIndex));
  return roundCurrency(Math.max(0, cumPrices[a] - cumPrices[b]));
}

export function computeEstimatedPickupIso(
  startAt: string | null | undefined,
  orderedStops: ReadonlyArray<Pick<StopLocationModel, "estimatedOffsetMinutes">>,
  boardIndex: number
): string | null {
  if (!startAt) return null;
  const startMs = new Date(startAt).getTime();
  if (Number.isNaN(startMs)) return null;

  if (boardIndex === 0) {
    return startAt;
  }

  const stop = orderedStops[boardIndex - 1];
  if (
    stop &&
    typeof stop.estimatedOffsetMinutes === "number" &&
    Number.isFinite(stop.estimatedOffsetMinutes)
  ) {
    return new Date(startMs + stop.estimatedOffsetMinutes * 60_000).toISOString();
  }

  return null;
}

export function getSegmentRemainingSeats(
  legRemainingSeatCounts: ReadonlyArray<number> | null | undefined,
  boardIndex: number,
  alightIndex: number,
  fallbackSeats: number
): number {
  if (!legRemainingSeatCounts || legRemainingSeatCounts.length === 0) {
    return Math.max(0, fallbackSeats);
  }
  const start = Math.max(0, boardIndex);
  const end = Math.min(legRemainingSeatCounts.length, alightIndex);
  if (start >= end) {
    return 0;
  }
  let min = Infinity;
  for (let i = start; i < end; i += 1) {
    if (legRemainingSeatCounts[i] < min) {
      min = legRemainingSeatCounts[i];
    }
  }
  return Number.isFinite(min) ? Math.max(0, min) : Math.max(0, fallbackSeats);
}

export function formatMatchedStopLabel(stop?: MatchedStopModel | null): string {
  if (!stop) return "";
  return [stop.address, stop.city].filter((v) => Boolean(v?.trim())).join(", ");
}
