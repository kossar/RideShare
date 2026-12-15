import type {
  MatchedStopModel,
  StopLocationModel,
  TransportAdListModel,
  TransportOfferModel,
} from "../api/types";
import type { StopLocationDraft } from "../types/adWizardTypes";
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

function isIntermediateMatchedStop(stop?: MatchedStopModel | null): stop is MatchedStopModel & {
  stopId: string;
} {
  return Boolean(
    stop &&
    !stop.isRouteOrigin &&
    !stop.isRouteDestination &&
    typeof stop.stopId === "string" &&
    stop.stopId.trim().length > 0
  );
}

export function buildAdDetailPath(
  ad: Pick<
    TransportAdListModel,
    "id" | "isTransportNeed" | "matchedPickupStop" | "matchedDropoffStop"
  >
): string {
  const basePath = ad.isTransportNeed ? `/transportneeds/${ad.id}` : `/transportoffers/${ad.id}`;
  if (ad.isTransportNeed) {
    return basePath;
  }

  const params = new URLSearchParams();
  if (isIntermediateMatchedStop(ad.matchedPickupStop)) {
    params.set("pickupStopId", ad.matchedPickupStop.stopId.trim());
  }
  if (isIntermediateMatchedStop(ad.matchedDropoffStop)) {
    params.set("dropoffStopId", ad.matchedDropoffStop.stopId.trim());
  }

  const qs = params.toString();
  return qs ? `${basePath}?${qs}` : basePath;
}

export function resolveInitialSegmentStopIds(
  search: string,
  orderedStops: ReadonlyArray<Pick<StopLocationModel, "id">>
): { pickupStopId: string | null; dropoffStopId: string | null } {
  if (!search || orderedStops.length === 0) {
    return { pickupStopId: null, dropoffStopId: null };
  }

  const params = new URLSearchParams(search);
  const rawPickup = params.get("pickupStopId")?.trim() || null;
  const rawDropoff = params.get("dropoffStopId")?.trim() || null;
  if (!rawPickup && !rawDropoff) {
    return { pickupStopId: null, dropoffStopId: null };
  }

  const pickupIdx = rawPickup ? orderedStops.findIndex((s) => s.id === rawPickup) : -1;
  const dropoffIdx = rawDropoff ? orderedStops.findIndex((s) => s.id === rawDropoff) : -1;

  const pickupStopId = pickupIdx >= 0 ? (orderedStops[pickupIdx].id ?? null) : null;
  const dropoffStopId = dropoffIdx >= 0 ? (orderedStops[dropoffIdx].id ?? null) : null;

  if (pickupStopId === null && dropoffStopId === null) {
    return { pickupStopId: null, dropoffStopId: null };
  }

  const boardIndex = pickupIdx >= 0 ? 1 + pickupIdx : 0;
  const alightIndex = dropoffIdx >= 0 ? 1 + dropoffIdx : orderedStops.length + 1;
  if (boardIndex >= alightIndex) {
    return { pickupStopId: null, dropoffStopId: null };
  }

  return { pickupStopId, dropoffStopId };
}

export function computeOfferEditSeatFloor(
  offer: Pick<
    TransportOfferModel,
    "availableSeatCount" | "legRemainingSeatCounts" | "remainingSeatCount"
  >
): { occupiedSeats: number; minEditableSeats: number } {
  const totalSeats = Math.max(1, offer.availableSeatCount ?? 1);
  const legRemaining = offer.legRemainingSeatCounts;
  const minRemaining =
    legRemaining && legRemaining.length > 0
      ? Math.min(...legRemaining)
      : typeof offer.remainingSeatCount === "number"
        ? offer.remainingSeatCount
        : totalSeats;
  const occupiedSeats = Math.max(0, totalSeats - Math.max(0, minRemaining));
  return {
    occupiedSeats,
    minEditableSeats: Math.max(1, occupiedSeats),
  };
}

export function getOrderedBookedStopIds(
  offer: Pick<TransportOfferModel, "bookedStopIds" | "stopLocations">
): string[] {
  const bookedIds = (offer.bookedStopIds ?? []).filter(
    (id): id is string => typeof id === "string" && id.length > 0
  );
  if (bookedIds.length === 0) {
    return [];
  }
  const bookedSet = new Set(bookedIds);
  const orderedFromStops = [...(offer.stopLocations ?? [])]
    .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
    .map((s) => s.id)
    .filter((id): id is string => typeof id === "string" && bookedSet.has(id));
  return orderedFromStops.length === bookedIds.length ? orderedFromStops : bookedIds;
}

export function canSwapAdjacentStops(
  stops: ReadonlyArray<Pick<StopLocationDraft, "id">>,
  index: number,
  direction: -1 | 1,
  bookedStopIdSet: ReadonlySet<string>
): boolean {
  const targetIndex = index + direction;
  if (targetIndex < 0 || targetIndex >= stops.length) {
    return false;
  }
  const currentId = stops[index]?.id;
  const targetId = stops[targetIndex]?.id;
  const currentBooked = Boolean(currentId && bookedStopIdSet.has(currentId));
  const targetBooked = Boolean(targetId && bookedStopIdSet.has(targetId));
  return !(currentBooked && targetBooked);
}

export type BookedStopViolation = "removed" | "reordered" | null;

export function validateBookedStopsIntegrity(
  stops: ReadonlyArray<Pick<StopLocationDraft, "id">>,
  orderedBookedStopIds: ReadonlyArray<string>
): BookedStopViolation {
  if (orderedBookedStopIds.length === 0) {
    return null;
  }
  const presentIds = new Set(
    stops.map((s) => s.id).filter((id): id is string => typeof id === "string" && id.length > 0)
  );
  for (const bookedId of orderedBookedStopIds) {
    if (!presentIds.has(bookedId)) {
      return "removed";
    }
  }
  const bookedSet = new Set(orderedBookedStopIds);
  const currentBookedOrder = stops
    .map((s) => s.id)
    .filter((id): id is string => typeof id === "string" && bookedSet.has(id));
  if (currentBookedOrder.length !== orderedBookedStopIds.length) {
    return "removed";
  }
  for (let i = 0; i < orderedBookedStopIds.length; i += 1) {
    if (currentBookedOrder[i] !== orderedBookedStopIds[i]) {
      return "reordered";
    }
  }
  return null;
}
