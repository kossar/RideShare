import { afterEach, describe, expect, it } from "vitest";
import i18n, { setAppLanguage } from "../i18n";
import {
  estimateRouteMetrics,
  formatDistanceKm,
  formatRouteDuration,
  formatRouteSummary,
  hasValidRouteCoordinates,
  haversineDistanceKm,
} from "./routeMetrics";

describe("routeMetrics", () => {
  afterEach(async () => {
    await setAppLanguage("et");
  });

  it("validates route coordinates strictly", () => {
    expect(hasValidRouteCoordinates(59.437, 24.7536, 58.378, 26.729)).toBe(true);
    expect(hasValidRouteCoordinates(null, 24.7536, 58.378, 26.729)).toBe(false);
    expect(hasValidRouteCoordinates(59.437, undefined, 58.378, 26.729)).toBe(false);
    expect(hasValidRouteCoordinates(Number.NaN, 24.7536, 58.378, 26.729)).toBe(false);
    expect(hasValidRouteCoordinates(95, 24.7536, 58.378, 26.729)).toBe(false);
    expect(hasValidRouteCoordinates(59.437, 190, 58.378, 26.729)).toBe(false);
  });

  it("computes Haversine distance and driving/time estimates accurately", () => {
    // Tallinn -> Tartu (~163 km direct)
    const direct = haversineDistanceKm(59.437, 24.7536, 58.378, 26.729);
    expect(direct).toBeGreaterThan(160);
    expect(direct).toBeLessThan(167);

    const metrics = estimateRouteMetrics(59.437, 24.7536, 58.378, 26.729);
    expect(metrics.straightLineKm).toBeCloseTo(direct, 5);
    expect(metrics.estimatedDrivingKm).toBeCloseTo(direct * 1.2, 5);
    expect(metrics.estimatedMinutes).toBeGreaterThan(145);
    expect(metrics.estimatedMinutes).toBeLessThan(170);

    // Zero distance
    const zero = estimateRouteMetrics(59.437, 24.7536, 59.437, 24.7536);
    expect(zero.straightLineKm).toBe(0);
    expect(zero.estimatedDrivingKm).toBe(0);
    expect(zero.estimatedMinutes).toBe(0);
  });

  it("formats distances, durations, and localized route summaries in ET and EN", async () => {
    expect(formatDistanceKm(0)).toBe("0 km");
    expect(formatDistanceKm(4.26)).toBe("4.3 km");
    expect(formatDistanceKm(163.4)).toBe("163 km");

    await setAppLanguage("et");
    expect(formatRouteDuration(0, i18n.t.bind(i18n))).toBe("~0 min");
    expect(formatRouteDuration(34, i18n.t.bind(i18n))).toBe("~34 min");
    expect(formatRouteDuration(120, i18n.t.bind(i18n))).toBe("~2 h");
    expect(formatRouteDuration(157, i18n.t.bind(i18n))).toBe("~2 h 37 min");

    const tallinnTartu = estimateRouteMetrics(59.437, 24.7536, 58.378, 26.729);
    expect(formatRouteSummary(tallinnTartu, i18n.t.bind(i18n))).toMatch(
      /^~\d+ km \(otse \d+ km\) · ~2 h \d+ min$/
    );

    await setAppLanguage("en");
    expect(formatRouteSummary(tallinnTartu, i18n.t.bind(i18n))).toMatch(
      /^~\d+ km \(\d+ km direct\) · ~2 h \d+ min$/
    );
  });
});
