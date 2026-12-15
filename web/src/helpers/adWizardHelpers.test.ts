import { describe, expect, it } from "vitest";
import type { LocationModel, TransportAdListModel } from "../api/types";
import {
  areWizardLocationsIdentical,
  deduplicateSavedLocations,
  getDeparturePresetDate,
  pickDefaultSavedLocations,
  rankSavedLocations,
  resolveReturnLocationIds,
  validateReturnTrip,
} from "./adWizardHelpers";

describe("adWizardHelpers", () => {
  it("ranks saved locations by frequency in recent ads while preserving recency ties", () => {
    const locations: LocationModel[] = [
      { id: "loc-parnu", country: "Eesti", city: "Pärnu", address: "Rüütli 1" },
      { id: "loc-tartu", country: "Eesti", city: "Tartu", address: "Raekoja 1" },
      { id: "loc-tallinn", country: "Eesti", city: "Tallinn", address: "Viru 1" },
    ];
    const recentAds: TransportAdListModel[] = [
      {
        acceptedPaymentMethods: ["Cash"],
        id: "1",
        startLocationCity: "Tallinn",
        destinationLocationCity: "Tartu",
        personSeatCount: 2,
        price: 10,
        isTransportNeed: false,
        startAt: "2027-01-10T10:00:00Z",
        createdAt: "2026-12-01T10:00:00Z",
        userCanView: true,
        posterEmailConfirmed: true,
        posterReviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
        instantBookEnabled: false,
        instantBookVerifiedOnly: false,
        pendingRequestCount: 0,
        unreadMessageCount: 0,
      },
      {
        acceptedPaymentMethods: ["Cash"],
        id: "2",
        startLocationCity: "Tartu",
        destinationLocationCity: "Tallinn",
        personSeatCount: 2,
        price: 10,
        isTransportNeed: false,
        startAt: "2027-01-11T10:00:00Z",
        createdAt: "2026-12-02T10:00:00Z",
        userCanView: true,
        posterEmailConfirmed: true,
        posterReviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
        instantBookEnabled: false,
        instantBookVerifiedOnly: false,
        pendingRequestCount: 0,
        unreadMessageCount: 0,
      },
      {
        acceptedPaymentMethods: ["Cash"],
        id: "3",
        startLocationCity: "Tallinn",
        destinationLocationCity: "Narva",
        personSeatCount: 2,
        price: 15,
        isTransportNeed: false,
        startAt: "2027-01-12T10:00:00Z",
        createdAt: "2026-12-03T10:00:00Z",
        userCanView: true,
        posterEmailConfirmed: true,
        posterReviewCount: 0,
        driverReviewCount: 0,
        passengerReviewCount: 0,
        driverCompletedRidesCount: 0,
        passengerCompletedRidesCount: 0,
        acceptedCancellationCount: 0,
        lateCancellationCount: 0,
        instantBookEnabled: false,
        instantBookVerifiedOnly: false,
        pendingRequestCount: 0,
        unreadMessageCount: 0,
      },
    ];

    const ranked = rankSavedLocations(locations, recentAds);
    expect(ranked.map((l) => l.id)).toEqual(["loc-tallinn", "loc-tartu", "loc-parnu"]);
  });

  it("picks two distinct default saved locations when available", () => {
    const two = pickDefaultSavedLocations([
      { id: "loc-1", country: "Eesti", city: "Tallinn", address: "Viru 1" },
      { id: "loc-2", country: "Eesti", city: "Tartu", address: "Raekoja 1" },
    ]);
    expect(two.start?.id).toBe("loc-1");
    expect(two.destination?.id).toBe("loc-2");

    const one = pickDefaultSavedLocations([
      { id: "loc-1", country: "Eesti", city: "Tallinn", address: "Viru 1" },
    ]);
    expect(one.start?.id).toBe("loc-1");
    expect(one.destination).toBeUndefined();

    expect(pickDefaultSavedLocations([])).toEqual({});
  });

  it("computes future dates for quick departure presets across times of day", () => {
    const morning = new Date(2026, 4, 13, 9, 30, 0, 0); // Wednesday 09:30
    const evening = getDeparturePresetDate("todayEvening", morning);
    expect(evening.getHours()).toBe(18);
    expect(evening.getDate()).toBe(13);

    const lateEvening = new Date(2026, 4, 13, 19, 15, 0, 0); // 19:15 -> falls forward to 21:00
    const nextEvening = getDeparturePresetDate("todayEvening", lateEvening);
    expect(nextEvening.getHours()).toBe(21);
    expect(nextEvening.getTime()).toBeGreaterThan(lateEvening.getTime());

    const veryLate = new Date(2026, 4, 13, 23, 30, 0, 0);
    expect(getDeparturePresetDate("todayEvening", veryLate).getTime()).toBeGreaterThan(
      veryLate.getTime()
    );

    const tomorrow = getDeparturePresetDate("tomorrowMorning", morning);
    expect(tomorrow.getDate()).toBe(14);
    expect(tomorrow.getHours()).toBe(8);

    const thisFri = getDeparturePresetDate("thisFriday", morning); // Wed -> Fri May 15 17:00
    expect(thisFri.getDay()).toBe(5);
    expect(thisFri.getDate()).toBe(15);
    expect(thisFri.getHours()).toBe(17);

    const fridayLate = new Date(2026, 4, 15, 18, 0, 0, 0); // Fri 18:00 -> next Fri May 22
    const nextFri = getDeparturePresetDate("thisFriday", fridayLate);
    expect(nextFri.getDay()).toBe(5);
    expect(nextFri.getDate()).toBe(22);
  });

  it("validates optional return trip departure time", () => {
    const now = new Date(2026, 4, 13, 10, 0, 0);
    const outbound = new Date(2026, 4, 13, 18, 0, 0);

    expect(validateReturnTrip(false, null, outbound, now)).toEqual({ valid: true });
    expect(validateReturnTrip(true, null, outbound, now)).toEqual({
      valid: false,
      errorKey: "validation.returnStartAtRequired",
    });
    expect(validateReturnTrip(true, new Date(2026, 4, 13, 9, 0, 0), outbound, now)).toEqual({
      valid: false,
      errorKey: "validation.startAtFuture",
    });
    expect(validateReturnTrip(true, new Date(2026, 4, 13, 17, 0, 0), outbound, now)).toEqual({
      valid: false,
      errorKey: "validation.returnStartAtAfterOutbound",
    });
    expect(validateReturnTrip(true, new Date(2026, 4, 14, 10, 0, 0), outbound, now)).toEqual({
      valid: true,
    });
  });

  it("deduplicates identical saved addresses and avoids picking duplicate defaults", () => {
    const withDuplicates: LocationModel[] = [
      { id: "loc-1", country: "Eesti", city: "Tallinn", address: "Viru 1" },
      { id: "loc-2", country: "eesti", city: " tallinn ", address: "VIRU 1" },
      { id: "loc-3", country: "Eesti", city: "Tartu", address: "Raekoja 1" },
    ];

    expect(deduplicateSavedLocations(withDuplicates).map((l) => l.id)).toEqual(["loc-1", "loc-3"]);
    expect(deduplicateSavedLocations(withDuplicates, "loc-2").map((l) => l.id)).toEqual([
      "loc-2",
      "loc-3",
    ]);

    const defaults = pickDefaultSavedLocations(withDuplicates);
    expect(defaults.start?.id).toBe("loc-1");
    expect(defaults.destination?.id).toBe("loc-3");
  });

  it("reuses outbound created location IDs on return trip when no saved IDs were selected", () => {
    expect(
      resolveReturnLocationIds("", "", {
        startLocationId: "created-start-1",
        destinationLocationId: "created-dest-1",
      })
    ).toEqual({
      startLocationId: "created-dest-1",
      destinationLocationId: "created-start-1",
    });

    expect(
      resolveReturnLocationIds("", "", {
        startLocation: { id: "nested-start" },
        destinationLocation: { id: "nested-dest" },
      })
    ).toEqual({
      startLocationId: "nested-dest",
      destinationLocationId: "nested-start",
    });
  });

  it("detects identical wizard start and destination locations by ID, normalized address, or coordinates", () => {
    const start = {
      country: "",
      province: "",
      city: "Tallinn",
      address: "Viru 1",
      description: "",
      latitude: null,
      longitude: null,
    };

    expect(
      areWizardLocationsIdentical(
        start,
        { ...start, country: "Eesti", city: " tallinn ", address: " VIRU 1 " },
        null,
        null,
        "Eesti"
      )
    ).toBe(true);

    expect(
      areWizardLocationsIdentical(
        start,
        { ...start, city: "Tartu", address: "Raekoja 1" },
        "loc-1",
        "loc-1",
        "Eesti"
      )
    ).toBe(true);

    expect(
      areWizardLocationsIdentical(
        { ...start, latitude: 59.437, longitude: 24.7536 },
        { ...start, address: "Viru keskus", latitude: 59.437, longitude: 24.7536 },
        null,
        null,
        "Eesti"
      )
    ).toBe(true);

    // Same city, different address and coordinates -> valid intra-city trip
    expect(
      areWizardLocationsIdentical(
        { ...start, latitude: 59.437, longitude: 24.7536 },
        { ...start, address: "Ülemiste tee 1", latitude: 59.4219, longitude: 24.7939 },
        null,
        null,
        "Eesti"
      )
    ).toBe(false);
  });
});
