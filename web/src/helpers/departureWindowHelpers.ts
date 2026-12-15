import type { DepartureTimeWindow } from "../api/types";

export const DEPARTURE_TIME_WINDOWS: readonly DepartureTimeWindow[] = [
  "Morning",
  "Afternoon",
  "Evening",
  "Night",
];

export const DEPARTURE_WINDOW_LABELS: Record<
  DepartureTimeWindow,
  { labelKey: string; chipKey: string }
> = {
  Morning: {
    labelKey: "ads.filter.departureWindowMorning",
    chipKey: "ads.filter.departureWindowMorningChip",
  },
  Afternoon: {
    labelKey: "ads.filter.departureWindowAfternoon",
    chipKey: "ads.filter.departureWindowAfternoonChip",
  },
  Evening: {
    labelKey: "ads.filter.departureWindowEvening",
    chipKey: "ads.filter.departureWindowEveningChip",
  },
  Night: {
    labelKey: "ads.filter.departureWindowNight",
    chipKey: "ads.filter.departureWindowNightChip",
  },
};

export function getLocalUtcOffsetMinutes(): number {
  const offset = -new Date().getTimezoneOffset();
  return offset === 0 ? 0 : offset;
}

export function parseDepartureWindowsParam(rawValues: readonly string[]): DepartureTimeWindow[] {
  const matched = new Set<DepartureTimeWindow>();
  for (const raw of rawValues) {
    for (const token of raw.split(",")) {
      const normalized = token.trim().toLowerCase();
      if (!normalized) continue;
      const found = DEPARTURE_TIME_WINDOWS.find((w) => w.toLowerCase() === normalized);
      if (found) {
        matched.add(found);
      }
    }
  }
  return DEPARTURE_TIME_WINDOWS.filter((w) => matched.has(w));
}

export function parseUtcOffsetMinutesParam(raw: string | null): string {
  if (!raw) return "";
  const trimmed = raw.trim();
  if (!/^-?\d+$/.test(trimmed)) return "";
  const parsed = Number.parseInt(trimmed, 10);
  if (!Number.isInteger(parsed) || parsed < -720 || parsed > 840) {
    return "";
  }
  return String(parsed);
}

export function toggleDepartureWindow(
  current: readonly DepartureTimeWindow[],
  target: DepartureTimeWindow
): DepartureTimeWindow[] {
  const next = new Set(current);
  if (next.has(target)) {
    next.delete(target);
  } else {
    next.add(target);
  }
  return DEPARTURE_TIME_WINDOWS.filter((w) => next.has(w));
}
