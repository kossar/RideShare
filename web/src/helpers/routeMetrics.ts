import type { TFunction } from "i18next";

const EARTH_RADIUS_KM = 6371;
const ESTIMATED_ROAD_FACTOR = 1.2;
const AVERAGE_INTERCITY_SPEED_KMH = 75;

export interface RouteMetrics {
  straightLineKm: number;
  estimatedDrivingKm: number;
  estimatedMinutes: number;
}

export function hasValidRouteCoordinates(
  startLat?: number | null,
  startLng?: number | null,
  destLat?: number | null,
  destLng?: number | null
): boolean {
  return (
    typeof startLat === "number" &&
    typeof startLng === "number" &&
    typeof destLat === "number" &&
    typeof destLng === "number" &&
    Number.isFinite(startLat) &&
    Number.isFinite(startLng) &&
    Number.isFinite(destLat) &&
    Number.isFinite(destLng) &&
    startLat >= -90 &&
    startLat <= 90 &&
    destLat >= -90 &&
    destLat <= 90 &&
    startLng >= -180 &&
    startLng <= 180 &&
    destLng >= -180 &&
    destLng <= 180
  );
}

function toRadians(deg: number): number {
  return (deg * Math.PI) / 180;
}

export function haversineDistanceKm(
  startLat: number,
  startLng: number,
  destLat: number,
  destLng: number
): number {
  const dLat = toRadians(destLat - startLat);
  const dLng = toRadians(destLng - startLng);
  const a =
    Math.sin(dLat / 2) * Math.sin(dLat / 2) +
    Math.cos(toRadians(startLat)) *
      Math.cos(toRadians(destLat)) *
      Math.sin(dLng / 2) *
      Math.sin(dLng / 2);
  const c = 2 * Math.atan2(Math.sqrt(a), Math.sqrt(Math.max(0, 1 - a)));
  return EARTH_RADIUS_KM * c;
}

export function estimateRouteMetrics(
  startLat: number,
  startLng: number,
  destLat: number,
  destLng: number
): RouteMetrics {
  const straightLineKm = haversineDistanceKm(startLat, startLng, destLat, destLng);
  const estimatedDrivingKm = straightLineKm * ESTIMATED_ROAD_FACTOR;
  const estimatedMinutes =
    straightLineKm <= 0.05
      ? 0
      : Math.max(1, Math.round((estimatedDrivingKm / AVERAGE_INTERCITY_SPEED_KMH) * 60));

  return {
    straightLineKm,
    estimatedDrivingKm,
    estimatedMinutes,
  };
}

export function formatDistanceKm(km: number): string {
  if (!Number.isFinite(km) || km <= 0) return "0 km";
  if (km < 10) return `${km.toFixed(1)} km`;
  return `${Math.round(km)} km`;
}

export function formatRouteDuration(minutes: number, t: TFunction): string {
  if (!Number.isFinite(minutes) || minutes <= 0) {
    return t("ads.map.durationMinutes", { minutes: 0 });
  }
  const rounded = Math.round(minutes);
  if (rounded < 60) {
    return t("ads.map.durationMinutes", { minutes: rounded });
  }
  const hours = Math.floor(rounded / 60);
  const remMinutes = rounded % 60;
  if (remMinutes === 0) {
    return t("ads.map.durationHours", { hours });
  }
  return t("ads.map.durationHoursMinutes", { hours, minutes: remMinutes });
}

export function formatRouteSummary(metrics: RouteMetrics, t: TFunction): string {
  return t("ads.map.routeSummary", {
    drivingKm: formatDistanceKm(metrics.estimatedDrivingKm),
    directKm: formatDistanceKm(metrics.straightLineKm),
    duration: formatRouteDuration(metrics.estimatedMinutes, t),
  });
}
