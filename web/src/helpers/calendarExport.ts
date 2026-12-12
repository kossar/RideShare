export interface CalendarEventInput {
  originCity: string;
  originAddress?: string | null;
  destinationCity: string;
  destinationAddress?: string | null;
  startAt: string;
  estimatedMinutes?: number | null;
  deepLinkPath?: string | null;
}

function toUtcCompact(date: Date): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  return (
    `${date.getUTCFullYear()}` +
    `${pad(date.getUTCMonth() + 1)}` +
    `${pad(date.getUTCDate())}T` +
    `${pad(date.getUTCHours())}` +
    `${pad(date.getUTCMinutes())}` +
    `${pad(date.getUTCSeconds())}Z`
  );
}

function buildEventDates(
  startAt: string,
  estimatedMinutes?: number | null
): {
  start: Date;
  end: Date;
} {
  const parsed = new Date(startAt);
  const start = Number.isNaN(parsed.getTime()) ? new Date() : parsed;
  const duration =
    typeof estimatedMinutes === "number" &&
    Number.isFinite(estimatedMinutes) &&
    estimatedMinutes > 0
      ? Math.max(15, Math.round(estimatedMinutes))
      : 60;
  const end = new Date(start.getTime() + duration * 60_000);
  return { start, end };
}

function formatLocationLabel(city: string, address?: string | null): string {
  const trimmedAddress = address?.trim();
  const trimmedCity = city.trim();
  return trimmedAddress ? `${trimmedAddress}, ${trimmedCity}` : trimmedCity;
}

function buildDetailsText(event: CalendarEventInput): string {
  const originLabel = formatLocationLabel(event.originCity, event.originAddress);
  const destLabel = formatLocationLabel(event.destinationCity, event.destinationAddress);
  const lines = [
    `Tahan Küüti: ${event.originCity} → ${event.destinationCity}`,
    `Pickup: ${originLabel}`,
    `Drop-off: ${destLabel}`,
  ];
  if (event.deepLinkPath && typeof window !== "undefined") {
    lines.push(`View ride: ${new URL(event.deepLinkPath, window.location.origin).toString()}`);
  }
  return lines.join("\n");
}

export function buildGoogleCalendarUrl(event: CalendarEventInput): string {
  const { start, end } = buildEventDates(event.startAt, event.estimatedMinutes);
  const params = new URLSearchParams({
    action: "TEMPLATE",
    text: `Tahan Küüti: ${event.originCity} → ${event.destinationCity}`,
    dates: `${toUtcCompact(start)}/${toUtcCompact(end)}`,
    location: `${formatLocationLabel(event.originCity, event.originAddress)} → ${formatLocationLabel(event.destinationCity, event.destinationAddress)}`,
    details: buildDetailsText(event),
  });
  return `https://calendar.google.com/calendar/render?${params.toString()}`;
}

export function buildOutlookCalendarUrl(event: CalendarEventInput): string {
  const { start, end } = buildEventDates(event.startAt, event.estimatedMinutes);
  const params = new URLSearchParams({
    path: "/calendar/action/compose",
    rru: "addevent",
    subject: `Tahan Küüti: ${event.originCity} → ${event.destinationCity}`,
    startdt: start.toISOString(),
    enddt: end.toISOString(),
    location: `${formatLocationLabel(event.originCity, event.originAddress)} → ${formatLocationLabel(event.destinationCity, event.destinationAddress)}`,
    body: buildDetailsText(event),
  });
  return `https://outlook.live.com/calendar/0/action/compose?${params.toString()}`;
}

function sanitizeSlug(value: string): string {
  return value
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "");
}

export function buildCalendarFilename(originCity: string, destinationCity: string): string {
  const originSlug = sanitizeSlug(originCity);
  const destSlug = sanitizeSlug(destinationCity);
  if (!originSlug || !destSlug) {
    return "rideshare-trip.ics";
  }
  return `rideshare-${originSlug}-${destSlug}.ics`;
}

export function triggerIcsDownload(content: string, filename: string): void {
  const blob = new Blob([content], { type: "text/calendar;charset=utf-8" });
  const objectUrl = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = filename;
  document.body.appendChild(anchor);
  anchor.click();
  document.body.removeChild(anchor);
  URL.revokeObjectURL(objectUrl);
}
