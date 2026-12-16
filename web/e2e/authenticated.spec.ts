import { expect, Page, test } from "@playwright/test";
import {
  attachErrorTrackers,
  createMockJwt,
  expectFitsViewportWidth,
  expectNoHorizontalOverflow,
  mockExternalAssets,
} from "./helpers";

interface MockVehicle {
  id: string;
  make: string | null;
  model: string | null;
  number: string;
}

interface MockLocation {
  id: string;
  country: string;
  province?: string | null;
  city: string;
  address: string;
  description?: string | null;
  latitude?: number | null;
  longitude?: number | null;
}

interface MockNeed {
  id: string;
  userId: string;
  isOwner: boolean;
  startLocation: MockLocation;
  destinationLocation: MockLocation;
  personCount: number;
  price: number;
  isAd: boolean;
  description?: string | null;
  startAt: string;
  createdAt: string;
  poster?: {
    firstName: string;
    lastName: string;
    email: string;
    phoneNumber?: string | null;
    emailConfirmed: boolean;
    averageRating?: number | null;
    reviewCount: number;
  };
}

interface MockMatch {
  id: string;
  transportNeedId?: string | null;
  transportOfferId?: string | null;
  submitterUserId: string;
  status: string;
  availableSeatCount?: number | null;
  personCount?: number | null;
  price: number;
  description?: string | null;
  canDecide: boolean;
  canCancel: boolean;
  unreadMessageCount: number;
  vehicle?: MockVehicle | null;
  submitter: {
    firstName: string;
    lastName: string;
    email: string;
    phoneNumber?: string | null;
    emailConfirmed: boolean;
    averageRating?: number | null;
    reviewCount: number;
  };
}

const CURRENT_USER_ID = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
const OTHER_USER_ID = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
const MOCK_JWT = createMockJwt({
  sub: CURRENT_USER_ID,
  email: "mari@rideshare.ee",
});

function createInitialState() {
  const activeNeedId = "11111111-1111-1111-1111-111111111111";
  const otherNeedId = "22222222-2222-2222-2222-222222222222";
  const expiredNeedId = "33333333-3333-3333-3333-333333333333";

  const needs: MockNeed[] = [
    {
      id: activeNeedId,
      userId: CURRENT_USER_ID,
      isOwner: true,
      startLocation: {
        id: "loc-1",
        country: "Eesti",
        city: "Tallinn",
        address: "Viru väljak 4",
        latitude: 59.437,
        longitude: 24.7536,
      },
      destinationLocation: {
        id: "loc-2",
        country: "Eesti",
        city: "Pärnu",
        address: "Rüütli 14",
        latitude: 58.3859,
        longitude: 24.4971,
      },
      personCount: 1,
      price: 12,
      isAd: true,
      description: "Hommikune sõit",
      startAt: "2027-05-15T08:30:00Z",
      createdAt: "2026-12-01T10:00:00Z",
      poster: {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5550 1111",
        emailConfirmed: true,
        averageRating: 4.9,
        reviewCount: 4,
      },
    },
    {
      id: otherNeedId,
      userId: OTHER_USER_ID,
      isOwner: false,
      startLocation: {
        id: "loc-3",
        country: "Eesti",
        city: "Tartu",
        address: "Raekoja plats 1",
        latitude: 58.378,
        longitude: 26.729,
      },
      destinationLocation: {
        id: "loc-4",
        country: "Eesti",
        city: "Viljandi",
        address: "Lossi 5",
        latitude: 58.3639,
        longitude: 25.59,
      },
      personCount: 2,
      price: 9,
      isAd: true,
      description: "Kaasa kaks kotti",
      startAt: "2027-06-01T12:00:00Z",
      createdAt: "2026-12-02T10:00:00Z",
      poster: {
        firstName: "Ott",
        lastName: "Kask",
        email: "ott@rideshare.ee",
        phoneNumber: "+372 5550 2222",
        emailConfirmed: true,
        averageRating: 4.7,
        reviewCount: 2,
      },
    },
    {
      id: expiredNeedId,
      userId: CURRENT_USER_ID,
      isOwner: true,
      startLocation: {
        id: "loc-5",
        country: "Eesti",
        city: "Rakvere",
        address: "Keskväljak 2",
        latitude: 59.3464,
        longitude: 26.3558,
      },
      destinationLocation: {
        id: "loc-6",
        country: "Eesti",
        city: "Narva",
        address: "Peetri plats 3",
        latitude: 59.3772,
        longitude: 28.1903,
      },
      personCount: 1,
      price: 8,
      isAd: true,
      description: "Aegunud kuulutus",
      startAt: "2025-01-10T09:00:00Z",
      createdAt: "2025-01-01T09:00:00Z",
      poster: {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5550 1111",
        emailConfirmed: true,
        averageRating: 4.9,
        reviewCount: 4,
      },
    },
  ];

  const matchesByNeed: Record<string, MockMatch[]> = {
    [activeNeedId]: [
      {
        id: "44444444-4444-4444-4444-444444444444",
        transportNeedId: activeNeedId,
        submitterUserId: OTHER_USER_ID,
        status: "Submitted",
        availableSeatCount: 3,
        price: 12,
        description: "Sõidan sama teed.",
        canDecide: true,
        canCancel: false,
        unreadMessageCount: 0,
        vehicle: {
          id: "veh-other",
          make: "Škoda",
          model: "Octavia",
          number: "555ABC",
        },
        submitter: {
          firstName: "Ott",
          lastName: "Kask",
          email: "ott@rideshare.ee",
          phoneNumber: "+372 5550 2222",
          emailConfirmed: true,
          averageRating: 4.7,
          reviewCount: 2,
        },
      },
    ],
    [otherNeedId]: [],
  };

  const vehicles: MockVehicle[] = [];
  const locations: MockLocation[] = [];
  const createdLocations: MockLocation[] = [];
  const offers: MockNeed[] = [];
  let nextIdCounter = 100;

  return {
    activeNeedId,
    otherNeedId,
    expiredNeedId,
    needs,
    offers,
    matchesByNeed,
    vehicles,
    locations,
    createdLocations,
    nextId: (prefix: string) => `${prefix}-${++nextIdCounter}`,
  };
}

function toListModel(ad: MockNeed, isTransportNeed = true) {
  return {
    id: ad.id,
    startLocationCity: ad.startLocation.city,
    destinationLocationCity: ad.destinationLocation.city,
    startLatitude: ad.startLocation.latitude ?? null,
    startLongitude: ad.startLocation.longitude ?? null,
    destinationLatitude: ad.destinationLocation.latitude ?? null,
    destinationLongitude: ad.destinationLocation.longitude ?? null,
    personSeatCount: ad.personCount,
    price: ad.price,
    isTransportNeed,
    startAt: ad.startAt,
    createdAt: ad.createdAt,
    userCanView: true,
  };
}

async function setupAuthenticatedMockApi(page: Page) {
  await mockExternalAssets(page);
  const state = createInitialState();

  await page.route("**/api/v1/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname.replace(/^.*\/api\/v1/, "");
    const method = request.method().toUpperCase();

    const json = (status: number, body: unknown) =>
      route.fulfill({
        status,
        contentType: "application/json",
        body: JSON.stringify(body),
      });

    if (path === "/Account/Login" && method === "POST") {
      return json(200, {
        token: MOCK_JWT,
        refreshToken: "mock-refresh-token",
        expiresAt: "2027-01-01T00:00:00Z",
        firstName: "Mari",
        lastName: "Tamm",
      });
    }

    if (path === "/Account/Profile" && method === "GET") {
      return json(200, {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5550 1111",
        createdAt: "2026-01-01T00:00:00Z",
        emailConfirmed: true,
        averageRating: 4.9,
        reviewCount: 4,
      });
    }

    const publicProfileMatch = path.match(/^\/Users\/([^/]+)\/public-profile$/);
    if (publicProfileMatch && method === "GET") {
      const targetId = publicProfileMatch[1];
      if (targetId === OTHER_USER_ID) {
        return json(200, {
          id: OTHER_USER_ID,
          firstName: "Ott",
          memberSince: "2025-11-15T10:00:00Z",
          emailConfirmed: true,
          completedRidesCount: 5,
          averageRating: 4.7,
          reviewCount: 2,
          recentReviews: {
            items: [
              {
                id: "rev-e2e-1",
                transportId: "tr-e2e-1",
                reviewerId: CURRENT_USER_ID,
                reviewerName: "Mari Tamm",
                revieweeId: OTHER_USER_ID,
                rating: 5,
                comment: "Väga usaldusväärne kaasreisija.",
                createdAt: "2026-12-01T12:00:00Z",
              },
            ],
            page: 1,
            pageSize: 10,
            totalCount: 1,
            totalPages: 1,
          },
        });
      }
      return json(404, { status: 404, title: "User not found." });
    }

    if (path === "/Account/Sessions" && method === "GET") {
      return json(200, { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 1 });
    }

    if (path === "/Notifications" && method === "GET") {
      return json(200, { items: [], unreadCount: 0 });
    }

    if (path === "/Notifications/Preferences" && method === "GET") {
      return json(200, { preferences: [] });
    }

    if (path === "/Locations" && method === "GET") {
      return json(200, {
        items: state.locations,
        page: 1,
        pageSize: 50,
        totalCount: state.locations.length,
        totalPages: 1,
      });
    }

    if (path === "/Transports/Latest" && method === "GET") {
      const active = state.needs.filter((n) => new Date(n.startAt).getTime() > Date.now());
      return json(
        200,
        active.map((n) => toListModel(n, true))
      );
    }

    if (path === "/Transports/frequent-routes" && method === "GET") {
      return json(200, []);
    }

    if (path === "/Transports/schedule" && method === "GET") {
      return json(200, {
        items: [],
        page: 1,
        pageSize: 5,
        totalCount: 0,
        totalPages: 1,
      });
    }

    if (path === "/TransportNeeds/mine" && method === "GET") {
      const status = url.searchParams.get("status") ?? "active";
      const now = Date.now();
      const mine = state.needs.filter((n) => {
        if (!n.isOwner) return false;
        const ts = new Date(n.startAt).getTime();
        return status === "past" ? ts <= now : ts > now;
      });
      return json(200, {
        items: mine.map((n) => toListModel(n, true)),
        page: 1,
        pageSize: 50,
        totalCount: mine.length,
        totalPages: 1,
      });
    }

    if (path === "/TransportOffers/mine" && method === "GET") {
      return json(200, {
        items: state.offers.map((o) => toListModel(o, false)),
        page: 1,
        pageSize: 50,
        totalCount: state.offers.length,
        totalPages: 1,
      });
    }

    if (path === "/TransportOffers" && method === "GET") {
      const active = state.offers.filter((o) => new Date(o.startAt).getTime() > Date.now());
      return json(200, {
        items: active.map((o) => toListModel(o, false)),
        page: 1,
        pageSize: 10,
        totalCount: active.length,
        totalPages: 1,
      });
    }

    if (path === "/TransportOffers" && method === "POST") {
      const body = request.postDataJSON() as Record<string, unknown>;
      const findLocation = (id: unknown) =>
        typeof id === "string"
          ? (state.locations.find((l) => l.id === id) ??
            state.createdLocations.find((l) => l.id === id))
          : undefined;
      const startLoc = findLocation(body.startLocationId) ?? (body.startLocation as MockLocation);
      const destLoc =
        findLocation(body.destinationLocationId) ?? (body.destinationLocation as MockLocation);
      const resolvedStart: MockLocation = {
        id: startLoc.id || state.nextId("loc"),
        country: startLoc.country || "Eesti",
        city: startLoc.city,
        address: startLoc.address,
        latitude: startLoc.latitude ?? 59.437,
        longitude: startLoc.longitude ?? 24.7536,
      };
      const resolvedDest: MockLocation = {
        id: destLoc.id || state.nextId("loc"),
        country: destLoc.country || "Eesti",
        city: destLoc.city,
        address: destLoc.address,
        latitude: destLoc.latitude ?? 58.378,
        longitude: destLoc.longitude ?? 26.729,
      };
      if (!body.startLocationId) state.createdLocations.push(resolvedStart);
      if (!body.destinationLocationId) state.createdLocations.push(resolvedDest);
      const created: MockNeed = {
        id: state.nextId("offer"),
        userId: CURRENT_USER_ID,
        isOwner: true,
        startLocation: resolvedStart,
        destinationLocation: resolvedDest,
        personCount: Number(body.availableSeatCount ?? 1),
        price: Number(body.price ?? 0),
        isAd: true,
        description: (body.description as string | null) ?? null,
        startAt: String(body.startAt),
        createdAt: new Date().toISOString(),
      };
      state.offers.unshift(created);
      return json(201, {
        ...created,
        startLocationId: created.startLocation.id,
        destinationLocationId: created.destinationLocation.id,
        vehicleId: (body.vehicleId as string | null) ?? "veh-1",
      });
    }

    const offerCloneMatch = path.match(/^\/TransportOffers\/([^/]+)\/clone$/);
    if (offerCloneMatch && method === "POST") {
      const id = offerCloneMatch[1];
      const existing = state.offers.find((o) => o.id === id);
      if (!existing) {
        return json(404, { title: "Not Found" });
      }
      const body = request.postDataJSON() as {
        startAt: string;
        reverseRoute?: boolean;
        copyStopLocations?: boolean;
      };
      const startLoc = body.reverseRoute ? existing.destinationLocation : existing.startLocation;
      const destLoc = body.reverseRoute ? existing.startLocation : existing.destinationLocation;
      const created: MockNeed = {
        ...existing,
        id: state.nextId("offer"),
        startLocation: { ...startLoc, id: state.nextId("loc") },
        destinationLocation: { ...destLoc, id: state.nextId("loc") },
        startAt: String(body.startAt),
        createdAt: new Date().toISOString(),
        isAd: true,
        isOwner: true,
      };
      state.offers.unshift(created);
      return json(201, {
        ...created,
        startLocationId: created.startLocation.id,
        destinationLocationId: created.destinationLocation.id,
        vehicleId: "veh-1",
        priorCompletedRidesWithViewer: 0,
      });
    }

    const offerMatch = path.match(/^\/TransportOffers\/([^/]+)$/);
    if (offerMatch && method === "GET") {
      const existing = state.offers.find((o) => o.id === offerMatch[1]);
      if (!existing) {
        return json(404, { title: "Not Found" });
      }
      return json(200, existing);
    }

    if (path === "/TransportNeeds" && method === "GET") {
      const active = state.needs.filter((n) => new Date(n.startAt).getTime() > Date.now());
      return json(200, {
        items: active.map((n) => toListModel(n, true)),
        page: 1,
        pageSize: 10,
        totalCount: active.length,
        totalPages: 1,
      });
    }

    if (path === "/TransportNeeds" && method === "POST") {
      const body = request.postDataJSON() as Record<string, unknown>;
      const findLocation = (id: unknown) =>
        typeof id === "string"
          ? (state.locations.find((l) => l.id === id) ??
            state.createdLocations.find((l) => l.id === id))
          : undefined;
      const startLoc = findLocation(body.startLocationId) ?? (body.startLocation as MockLocation);
      const destLoc =
        findLocation(body.destinationLocationId) ?? (body.destinationLocation as MockLocation);
      const resolvedStart: MockLocation = {
        id: startLoc.id || state.nextId("loc"),
        country: startLoc.country || "Eesti",
        city: startLoc.city,
        address: startLoc.address,
        latitude: startLoc.latitude ?? 59.437,
        longitude: startLoc.longitude ?? 24.7536,
      };
      const resolvedDest: MockLocation = {
        id: destLoc.id || state.nextId("loc"),
        country: destLoc.country || "Eesti",
        city: destLoc.city,
        address: destLoc.address,
        latitude: destLoc.latitude ?? 58.378,
        longitude: destLoc.longitude ?? 26.729,
      };
      if (!body.startLocationId) state.createdLocations.push(resolvedStart);
      if (!body.destinationLocationId) state.createdLocations.push(resolvedDest);
      const created: MockNeed = {
        id: state.nextId("need"),
        userId: CURRENT_USER_ID,
        isOwner: true,
        startLocation: resolvedStart,
        destinationLocation: resolvedDest,
        personCount: Number(body.personCount ?? 1),
        price: Number(body.price ?? 0),
        isAd: true,
        description: (body.description as string | null) ?? null,
        startAt: String(body.startAt),
        createdAt: new Date().toISOString(),
        poster: {
          firstName: "Mari",
          lastName: "Tamm",
          email: "mari@rideshare.ee",
          phoneNumber: "+372 5550 1111",
          emailConfirmed: true,
          averageRating: 4.9,
          reviewCount: 4,
        },
      };
      state.needs.unshift(created);
      state.matchesByNeed[created.id] = [];
      return json(201, {
        ...created,
        startLocationId: created.startLocation.id,
        destinationLocationId: created.destinationLocation.id,
      });
    }

    const needCloneMatch = path.match(/^\/TransportNeeds\/([^/]+)\/clone$/);
    if (needCloneMatch && method === "POST") {
      const id = needCloneMatch[1];
      const existing = state.needs.find((n) => n.id === id);
      if (!existing) {
        return json(404, { title: "Not Found" });
      }
      const body = request.postDataJSON() as {
        startAt: string;
        reverseRoute?: boolean;
        copyStopLocations?: boolean;
      };
      const startLoc = body.reverseRoute ? existing.destinationLocation : existing.startLocation;
      const destLoc = body.reverseRoute ? existing.startLocation : existing.destinationLocation;
      const created: MockNeed = {
        ...existing,
        id: state.nextId("need"),
        startLocation: { ...startLoc, id: state.nextId("loc") },
        destinationLocation: { ...destLoc, id: state.nextId("loc") },
        startAt: String(body.startAt),
        createdAt: new Date().toISOString(),
        isAd: true,
        isOwner: true,
      };
      state.needs.unshift(created);
      state.matchesByNeed[created.id] = [];
      return json(201, {
        ...created,
        startLocationId: created.startLocation.id,
        destinationLocationId: created.destinationLocation.id,
        priorCompletedRidesWithViewer: 0,
      });
    }

    const needMatch = path.match(/^\/TransportNeeds\/([^/]+)$/);
    if (needMatch) {
      const id = needMatch[1];
      const existing = state.needs.find((n) => n.id === id);
      if (!existing) {
        return json(404, { title: "Not Found" });
      }
      if (method === "GET") {
        return json(200, existing);
      }
      if (method === "PUT") {
        const body = request.postDataJSON() as Record<string, unknown>;
        existing.startAt = String(body.startAt);
        existing.price = Number(body.price ?? existing.price);
        existing.personCount = Number(body.personCount ?? existing.personCount);
        existing.description = (body.description as string | null) ?? existing.description;
        return json(200, existing);
      }
    }

    const getMatchesForNeed = path.match(/^\/Transports\/for-need\/([^/]+)$/);
    if (getMatchesForNeed && method === "GET") {
      const needId = getMatchesForNeed[1];
      const matches = state.matchesByNeed[needId] ?? [];
      return json(200, {
        items: matches,
        page: 1,
        pageSize: 50,
        totalCount: matches.length,
        totalPages: 1,
        hasMore: false,
      });
    }

    const offerForNeed = path.match(/^\/Transports\/offer-for-need\/([^/]+)$/);
    if (offerForNeed && method === "POST") {
      const needId = offerForNeed[1];
      const body = request.postDataJSON() as {
        vehicle?: { make?: string | null; model?: string | null; number: string };
        availableSeatCount: number;
        price: number;
        description?: string | null;
      };
      const created: MockMatch = {
        id: state.nextId("match"),
        transportNeedId: needId,
        submitterUserId: CURRENT_USER_ID,
        status: "Submitted",
        availableSeatCount: body.availableSeatCount,
        price: body.price,
        description: body.description ?? null,
        canDecide: false,
        canCancel: true,
        unreadMessageCount: 0,
        vehicle: body.vehicle
          ? {
              id: state.nextId("veh"),
              make: body.vehicle.make ?? null,
              model: body.vehicle.model ?? null,
              number: body.vehicle.number,
            }
          : null,
        submitter: {
          firstName: "Mari",
          lastName: "Tamm",
          email: "mari@rideshare.ee",
          phoneNumber: "+372 5550 1111",
          emailConfirmed: true,
          averageRating: 4.9,
          reviewCount: 4,
        },
      };
      state.matchesByNeed[needId] = [...(state.matchesByNeed[needId] ?? []), created];
      return json(201, created);
    }

    const acceptMatch = path.match(/^\/Transports\/([^/]+)\/accept$/);
    if (acceptMatch && method === "POST") {
      const matchId = acceptMatch[1];
      for (const list of Object.values(state.matchesByNeed)) {
        const found = list.find((m) => m.id === matchId);
        if (found) {
          found.status = "Accepted";
          found.canDecide = false;
          found.canCancel = true;
          return json(200, found);
        }
      }
      return json(404, { title: "Match not found" });
    }

    if (path === "/Vehicles" && method === "GET") {
      return json(200, {
        items: state.vehicles,
        page: 1,
        pageSize: 50,
        totalCount: state.vehicles.length,
        totalPages: 1,
      });
    }

    if (path === "/Vehicles" && method === "POST") {
      const body = request.postDataJSON() as {
        make?: string | null;
        model?: string | null;
        number: string;
      };
      const created: MockVehicle = {
        id: state.nextId("veh"),
        make: body.make ?? null,
        model: body.model ?? null,
        number: body.number,
      };
      state.vehicles.push(created);
      return json(201, created);
    }

    const vehicleMatch = path.match(/^\/Vehicles\/([^/]+)$/);
    if (vehicleMatch) {
      const vehId = vehicleMatch[1];
      const idx = state.vehicles.findIndex((v) => v.id === vehId);
      if (idx === -1) {
        return json(404, { title: "Vehicle not found" });
      }
      if (method === "PUT") {
        const body = request.postDataJSON() as {
          make?: string | null;
          model?: string | null;
          number: string;
        };
        state.vehicles[idx] = {
          ...state.vehicles[idx],
          make: body.make ?? null,
          model: body.model ?? null,
          number: body.number,
        };
        return json(200, state.vehicles[idx]);
      }
      if (method === "DELETE") {
        state.vehicles.splice(idx, 1);
        return json(200, {});
      }
    }

    return json(200, []);
  });

  return state;
}

async function seedAuthInBrowser(page: Page) {
  await page.addInitScript(
    ({ token }) => {
      window.localStorage.setItem(
        "rideshare_auth",
        JSON.stringify({
          token,
          refreshToken: "mock-refresh-token",
          firstname: "Mari",
          lastname: "Tamm",
        })
      );
    },
    { token: MOCK_JWT }
  );
}

test.describe("Authenticated RideShare user journeys", () => {
  test("login persists auth session and displays authenticated navigation", async ({
    page,
    isMobile,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await setupAuthenticatedMockApi(page);

    await page.goto("/identity/login");
    await expectNoHorizontalOverflow(page, "Login page");
    await page.locator("#login-email").fill("mari@rideshare.ee");
    await page.locator("#login-password").fill("Password1!");
    await page.getByRole("button", { name: "Logi sisse" }).click();

    await expect(page).toHaveURL(/\/$/);
    await expectNoHorizontalOverflow(page, "Authenticated home");
    if (isMobile) {
      await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
      await expect(page.getByRole("link", { name: "Minu plaan" })).toBeVisible();
      await expect(page.getByRole("link", { name: "Sõnumid" })).toBeVisible();
      await expect(page.getByRole("link", { name: "Minu kuulutused" })).toBeVisible();
      await expect(page.getByRole("link", { name: "Minu profiil" })).toBeVisible();
      await page.keyboard.press("Escape");
    } else {
      await expect(page.getByRole("button", { name: "Kasutaja menüü" })).toBeVisible();
      await expect(page.getByRole("button", { name: "Kasutaja menüü" })).toContainText("Mari");
      await expect(page.getByRole("link", { name: "Minu plaan" })).toBeVisible();
    }

    const storedAuth = await page.evaluate(() => window.localStorage.getItem("rideshare_auth"));
    expect(storedAuth).toContain(MOCK_JWT);

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("create ride need through multi-step wizard and see it in listings", async ({
    page,
    isMobile,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    await page.goto("/transportneeds/create");

    // Step 1: Start location
    await expectNoHorizontalOverflow(page, "Need wizard Step 1");
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Järgmine" }),
      page,
      "Need wizard Step 1 Next CTA"
    );
    await page.locator("#city").fill("Kuressaare");
    await page.locator("#address").fill("Lossi 1");
    await page.getByRole("button", { name: "Järgmine" }).click();

    // Step 2: Destination location
    await expectNoHorizontalOverflow(page, "Need wizard Step 2");
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Järgmine" }),
      page,
      "Need wizard Step 2 Next CTA"
    );
    await page.locator("#city").fill("Haapsalu");
    await page.locator("#address").fill("Posti 10");
    await page.getByRole("button", { name: "Järgmine" }).click();

    // Step 3: Ride details + DateTimePicker + preferences
    await expectNoHorizontalOverflow(page, "Need wizard Step 3");
    await page.locator("#person-count").fill("2");
    await page.locator("#price").fill("14");
    await page.locator("#comment").fill("Mugav reis");

    if (isMobile) {
      await page.getByRole("button", { name: "Homme hommikul" }).click();
    } else {
      const dateInput = page.getByLabel(/Algusaeg/i);
      await dateInput.click();
      await dateInput.pressSequentially("200520271030");
    }

    await page.getByRole("button", { name: "Väike pagas" }).click();
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Järgmine" }),
      page,
      "Need wizard Step 3 Next CTA"
    );
    await page.getByRole("button", { name: "Järgmine" }).click();

    // Step 4: Review & submit
    await expectNoHorizontalOverflow(page, "Need wizard Step 4");
    await expect(page.getByText(/Kuressaare/)).toBeVisible();
    await expect(page.getByText(/Haapsalu/)).toBeVisible();
    const finishBtn = page.getByRole("button", { name: "Lõpeta ja salvesta" });
    await expectFitsViewportWidth(finishBtn, page, "Need wizard Step 4 Finish CTA");
    await finishBtn.click();

    await expect(page).toHaveURL(/\/transportneeds$/);
    await expectNoHorizontalOverflow(page, "Need listings after create");
    await expect(page.getByText("Kuressaare")).toBeVisible();
    await expect(page.getByText("Haapsalu")).toBeVisible();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("submit ride offer as non-owner and accept submitted offer as ad owner", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    const state = await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    // Non-owner views route preview and submits an offer on another user's ride need
    await page.goto(`/transportneeds/${state.otherNeedId}`);
    await expect(page.getByRole("heading", { name: /Sõidusoov/i })).toBeVisible();
    await expect(page.getByText("Marsruudi eelvaade")).toBeVisible();
    await expect(page.getByText(/~\d+ km \(otse \d+ km\) · ~/)).toBeVisible();
    const previewMap = page.getByRole("region", { name: "Marsruudi kaardi eelvaade" });
    await expect(previewMap).toBeVisible();
    await expect(previewMap.locator(".leaflet-overlay-pane svg path").first()).toBeVisible();

    await page.getByRole("button", { name: "Peida kaart" }).click();
    await expect(previewMap).toBeHidden();
    await page.getByRole("button", { name: "Näita kaarti" }).click();
    await expect(previewMap).toBeVisible();

    await page.getByRole("button", { name: "Tee pakkumine" }).click();

    await page.getByLabel(/Sõiduki mark/i).fill("Toyota");
    await page.getByLabel(/Sõiduki mudel/i).fill("Corolla");
    await page.getByLabel(/Registrinumber/i).fill("321XYZ");
    await page.getByRole("button", { name: "Saada pakkumine" }).click();

    await expect(page.getByText("Pakkumine on esitatud.")).toBeVisible();
    await expect(page.getByText("Sinu tehtud pakkumine")).toBeVisible();
    await expect(page.getByText("Ootel")).toBeVisible();

    // Owner accepts a submitted offer on their own ride need
    await page.goto(`/transportneeds/${state.activeNeedId}`);
    await expect(page.getByText("Ott Kask")).toBeVisible();
    await page.getByRole("button", { name: "Kinnita" }).click();

    await expect(page.getByText("Broneering on kinnitatud.")).toBeVisible();
    await expect(page.getByText("Kinnitatud", { exact: true })).toBeVisible();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("clone expired ad from My Ads past tab to active without mutating past ad", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    const state = await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    await page.goto("/my-ads");
    await expectNoHorizontalOverflow(page, "My Ads");
    await page.getByRole("tab", { name: "Ajalugu / Aegunud" }).click();
    await expect(page.getByText("Rakvere → Narva")).toBeVisible();

    await page.getByRole("button", { name: "Sõida uuesti" }).click();
    const dialog = page.getByRole("dialog");
    await expect(dialog).toBeVisible();

    await dialog.getByRole("button", { name: "Homme hommikul" }).click();
    await dialog.getByRole("button", { name: "Loo kuulutus" }).click();

    await expect(page.getByText("Uus sõidukuulutus loodud.")).toBeVisible();
    await expect(page).toHaveURL(/\/transportneeds\/need-\d+$/);
    await expect(dialog).toBeHidden();
    await expect(page.getByText("Keskväljak 2, Rakvere, Eesti")).toBeVisible();
    await expect(page.getByText("Peetri plats 3, Narva, Eesti")).toBeVisible();
    await expect(page.getByText(/See kuulutus on aegunud/i)).toHaveCount(0);

    await page.goto("/my-ads");
    await expect(page.getByText("Rakvere → Narva")).toBeVisible();
    await page.getByRole("tab", { name: "Ajalugu / Aegunud" }).click();
    await expect(page.getByText("Rakvere → Narva")).toBeVisible();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("profile saved vehicles CRUD creates, edits, and deletes a vehicle", async ({ page }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    await page.goto("/account/profile?tab=vehicles");
    await expect(page.getByRole("heading", { name: "Minu sõidukid" })).toBeVisible();
    await expect(page.getByText("Sul ei ole veel ühtegi salvestatud sõidukit.")).toBeVisible();

    // Create vehicle
    await page.getByRole("button", { name: "Lisa sõiduk" }).click();
    await page.getByLabel(/Sõiduki mark/i).fill("Volvo");
    await page.getByLabel(/Sõiduki mudel/i).fill("V60");
    await page.getByLabel(/Registrinumber/i).fill("123ABC");
    await page.getByRole("button", { name: "Salvesta" }).click();

    await expect(page.getByText("Sõiduk on salvestatud.")).toBeVisible();
    await expect(page.getByText("Volvo V60")).toBeVisible();
    await expect(page.getByText("123ABC")).toBeVisible();

    // Edit vehicle
    await page.getByRole("button", { name: "Muuda Volvo V60" }).click();
    await page.getByLabel(/Registrinumber/i).fill("999XYZ");
    await page.getByRole("button", { name: "Salvesta" }).click();

    await expect(page.getByText("Sõiduk on salvestatud.")).toBeVisible();
    await expect(page.getByText("999XYZ")).toBeVisible();

    // Delete vehicle
    await page.getByRole("button", { name: "Kustuta Volvo V60" }).click();
    await page.getByRole("dialog").getByRole("button", { name: "Kustuta" }).click();

    await expect(page.getByText("Sõiduk on kustutatud.")).toBeVisible();
    await expect(page.getByText("Sul ei ole veel ühtegi salvestatud sõidukit.")).toBeVisible();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("faster ride offer posting with saved location chips, route swap, time preset, and return trip", async ({
    page,
    isMobile,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    const state = await setupAuthenticatedMockApi(page);
    state.locations.push(
      {
        id: "saved-loc-1",
        country: "Eesti",
        city: "Tallinn",
        address: "Viru väljak 4",
        latitude: 59.437,
        longitude: 24.7536,
      },
      {
        id: "saved-loc-2",
        country: "Eesti",
        city: "Tartu",
        address: "Raekoja plats 1",
        latitude: 58.378,
        longitude: 26.729,
      }
    );
    state.vehicles.push({
      id: "saved-veh-1",
      make: "Volvo",
      model: "V60",
      number: "123ABC",
    });
    await seedAuthInBrowser(page);

    await page.goto("/transportoffers/create");

    // Saved locations are auto-preselected and quick-pick chips are visible
    await expect(page.locator("#city")).toHaveValue("Tallinn");
    await expect(page.getByRole("button", { name: "Tallinn, Viru väljak 4" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Tartu, Raekoja plats 1" })).toBeVisible();

    // One-click swap origin / destination
    await page.getByRole("button", { name: "Vaheta algus- ja sihtkoht" }).click();
    await expect(page.locator("#city")).toHaveValue("Tartu");

    // Step 1 -> Step 2 -> Step 3 -> Step 4 using preselected values
    await page.getByRole("button", { name: "Järgmine" }).click();
    await expect(page.locator("#city")).toHaveValue("Tallinn");
    await page.getByRole("button", { name: "Järgmine" }).click();
    await expect(page.locator("#car-number")).toHaveValue("123ABC");
    await page.getByRole("button", { name: "Järgmine" }).click();

    // Step 4: Details + quick departure preset + return trip
    await page.locator("#seat-count").fill("3");
    await page.locator("#price").fill("12");
    await page.getByRole("button", { name: "Homme hommikul" }).click();
    await page.getByRole("checkbox", { name: "Lisa ka tagasisõidu kuulutus" }).check();

    if (isMobile) {
      await page.locator("#return-start-at").click();
      const pickerDialog = page.getByRole("dialog");
      await expect(pickerDialog).toBeVisible();
      await pickerDialog.getByRole("button", { name: "Next month" }).click();
      const day15 = pickerDialog.getByRole("gridcell", { name: "15", exact: true });
      await expect(day15).toHaveCount(1);
      await day15.click();
      await pickerDialog.getByRole("button", { name: "OK" }).click();
    } else {
      const returnDateInput = page.getByLabel(/Tagasisõidu algusaeg/i);
      await returnDateInput.click();
      await returnDateInput.pressSequentially("200520281830");
    }

    await page.getByRole("button", { name: "Järgmine" }).click();

    // Step 5: Review shows both outbound and return trip summary
    await expect(page.getByText(/Tagasisõit:/)).toBeVisible();
    await page.getByRole("button", { name: "Lõpeta ja salvesta" }).click();

    await expect(page).toHaveURL(/\/transportoffers$/);
    expect(state.offers).toHaveLength(2);
    expect(
      state.offers.some(
        (o) => o.startLocation.city === "Tartu" && o.destinationLocation.city === "Tallinn"
      )
    ).toBe(true);
    expect(
      state.offers.some(
        (o) => o.startLocation.city === "Tallinn" && o.destinationLocation.city === "Tartu"
      )
    ).toBe(true);

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("poster name on AdDetail navigates to public user trust profile (/users/:id)", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    await page.goto("/transportneeds/22222222-2222-2222-2222-222222222222");
    await page.getByRole("link", { name: "Ott Kask" }).click();

    await expect(page).toHaveURL(new RegExp(`/users/${OTHER_USER_ID}$`));
    await expect(page.getByRole("heading", { name: "Ott" })).toBeVisible();
    await expect(page.getByText("15.11.2025")).toBeVisible();
    await expect(page.getByText("5", { exact: true })).toBeVisible();
    await expect(page.getByText("Väga usaldusväärne kaasreisija.")).toBeVisible();
    await expect(page.getByText("ott@rideshare.ee")).toHaveCount(0);

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("email verification warning and stacked resend CTA stay visible in mobile viewport after wizard submit", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    const state = await setupAuthenticatedMockApi(page);
    state.locations.push(
      {
        id: "saved-loc-1",
        country: "Eesti",
        city: "Tallinn",
        address: "Viru väljak 4",
        latitude: 59.437,
        longitude: 24.7536,
      },
      {
        id: "saved-loc-2",
        country: "Eesti",
        city: "Tartu",
        address: "Raekoja plats 1",
        latitude: 58.378,
        longitude: 26.729,
      }
    );
    state.vehicles.push({
      id: "saved-veh-1",
      make: "Volvo",
      model: "V60",
      number: "123ABC",
    });

    await page.route("**/api/v1/TransportOffers", async (route) => {
      if (route.request().method().toUpperCase() === "POST") {
        await route.fulfill({
          status: 403,
          contentType: "application/json",
          body: JSON.stringify({
            code: "email_verification_required",
            messages: ["Verify your email first."],
          }),
        });
        return;
      }
      await route.fallback();
    });

    await page.route("**/api/v1/TransportNeeds", async (route) => {
      if (route.request().method().toUpperCase() === "POST") {
        await route.fulfill({
          status: 403,
          contentType: "application/json",
          body: JSON.stringify({
            code: "email_verification_required",
            messages: ["Verify your email first."],
          }),
        });
        return;
      }
      await route.fallback();
    });

    await seedAuthInBrowser(page);

    // 1. Offer wizard on 375x667 mobile viewport
    await page.setViewportSize({ width: 375, height: 667 });
    await page.goto("/transportoffers/create");

    await expect(page.locator("#city")).toHaveValue("Tallinn");
    await page.getByRole("button", { name: "Järgmine" }).click();
    await expect(page.locator("#city")).toHaveValue("Tartu");
    await page.getByRole("button", { name: "Järgmine" }).click();
    await expect(page.locator("#car-number")).toHaveValue("123ABC");
    await page.getByRole("button", { name: "Järgmine" }).click();

    await page.locator("#seat-count").fill("3");
    await page.locator("#price").fill("12");
    await page.getByRole("button", { name: "Homme hommikul" }).click();
    await page.getByRole("button", { name: "Järgmine" }).click();

    const finishOfferBtn = page.getByRole("button", { name: "Lõpeta ja salvesta" });
    await finishOfferBtn.scrollIntoViewIfNeeded();
    await finishOfferBtn.click();

    const offerBannerText = page.getByText(
      /Palun kinnita enne sõitude lisamist või broneerimist oma e-posti/i
    );
    const offerResendBtn = page.getByRole("button", { name: "Saada kinnituskiri uuesti" });
    await expect(offerBannerText).toBeVisible();
    await expect(offerResendBtn).toBeVisible();

    const offerTextBox = await offerBannerText.boundingBox();
    const offerBtnBox = await offerResendBtn.boundingBox();
    expect(offerTextBox).not.toBeNull();
    expect(offerBtnBox).not.toBeNull();
    // Both warning text and resend button are within the 375x667 viewport (below sticky 60px header)
    expect(offerTextBox!.y).toBeGreaterThanOrEqual(60);
    expect(offerBtnBox!.y + offerBtnBox!.height).toBeLessThanOrEqual(667);
    // Resend button stacks cleanly below the warning text without cramped multi-line wrapping
    expect(offerBtnBox!.y).toBeGreaterThanOrEqual(offerTextBox!.y + offerTextBox!.height - 1);
    expect(offerBtnBox!.height).toBeLessThanOrEqual(44);
    const offerOverflow = await page.evaluate(
      () => document.documentElement.scrollWidth > document.documentElement.clientWidth
    );
    expect(offerOverflow).toBe(false);

    // 2. Need wizard on 360x740 narrow mobile viewport
    await page.setViewportSize({ width: 360, height: 740 });
    await page.goto("/transportneeds/create");

    await expect(page.locator("#city")).toHaveValue("Tallinn");
    await page.getByRole("button", { name: "Järgmine" }).click();
    await expect(page.locator("#city")).toHaveValue("Tartu");
    await page.getByRole("button", { name: "Järgmine" }).click();

    await page.locator("#person-count").fill("1");
    await page.locator("#price").fill("10");
    await page.getByRole("button", { name: "Homme hommikul" }).click();
    await page.getByRole("button", { name: "Järgmine" }).click();

    const finishNeedBtn = page.getByRole("button", { name: "Lõpeta ja salvesta" });
    await finishNeedBtn.scrollIntoViewIfNeeded();
    await finishNeedBtn.click();

    const needBannerText = page.getByText(
      /Palun kinnita enne sõitude lisamist või broneerimist oma e-posti/i
    );
    const needResendBtn = page.getByRole("button", { name: "Saada kinnituskiri uuesti" });
    await expect(needBannerText).toBeVisible();
    await expect(needResendBtn).toBeVisible();

    const needTextBox = await needBannerText.boundingBox();
    const needBtnBox = await needResendBtn.boundingBox();
    expect(needTextBox).not.toBeNull();
    expect(needBtnBox).not.toBeNull();
    expect(needTextBox!.y).toBeGreaterThanOrEqual(60);
    expect(needBtnBox!.y + needBtnBox!.height).toBeLessThanOrEqual(740);
    expect(needBtnBox!.y).toBeGreaterThanOrEqual(needTextBox!.y + needTextBox!.height - 1);
    expect(needBtnBox!.height).toBeLessThanOrEqual(44);
    const needOverflow = await page.evaluate(
      () => document.documentElement.scrollWidth > document.documentElement.clientWidth
    );
    expect(needOverflow).toBe(false);

    const unexpectedConsoleErrors = consoleErrors.filter((msg) => !msg.includes("403 (Forbidden)"));
    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(
      unexpectedConsoleErrors,
      `Console errors: ${unexpectedConsoleErrors.join("\n")}`
    ).toEqual([]);
  });

  test("mobile Offer and Need creation wizards verify no horizontal overflow, visible CTAs, and validation/error banners across steps", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await setupAuthenticatedMockApi(page);
    await seedAuthInBrowser(page);

    await page.route("**/api/v1/TransportOffers", async (route) => {
      if (route.request().method().toUpperCase() === "POST") {
        await route.fulfill({
          status: 500,
          contentType: "application/json",
          body: JSON.stringify({ messages: ["Serveri viga pakkumise salvestamisel."] }),
        });
        return;
      }
      await route.fallback();
    });

    await page.route("**/api/v1/TransportNeeds", async (route) => {
      if (route.request().method().toUpperCase() === "POST") {
        await route.fulfill({
          status: 400,
          contentType: "application/json",
          body: JSON.stringify({ messages: ["Vigane sõidusoovi sisend."] }),
        });
        return;
      }
      await route.fallback();
    });

    // 1. Offer creation wizard on 375x812 viewport (all 5 steps + field validation + submit error banner)
    await page.setViewportSize({ width: 375, height: 812 });
    await page.goto("/transportoffers/create");

    // Step 1: empty validation + layout + CTA check
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 1");
    const offerNextBtn = page.getByRole("button", { name: "Järgmine" });
    await expectFitsViewportWidth(offerNextBtn, page, "Mobile Offer Step 1 Next CTA");
    await offerNextBtn.click();
    await expect(page.locator("#city-helper-text")).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 1 validation");

    await page.locator("#city").fill("Tallinn");
    await page.locator("#address").fill("Viru väljak 1");
    await offerNextBtn.click();

    // Step 2: identical destination validation + layout + Back/Next CTAs
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 2");
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Tagasi" }),
      page,
      "Mobile Offer Step 2 Back CTA"
    );
    await expectFitsViewportWidth(offerNextBtn, page, "Mobile Offer Step 2 Next CTA");
    await page.locator("#city").fill("Tallinn");
    await page.locator("#address").fill("Viru väljak 1");
    await offerNextBtn.click();
    await expect(page.getByText("Sihtkoht peab erinema alguskohast")).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 2 identical-route error");

    await page.locator("#city").fill("Tartu");
    await page.locator("#address").fill("Raekoja plats 1");
    await offerNextBtn.click();

    // Step 3: vehicle validation + layout + CTAs
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 3");
    await expectFitsViewportWidth(offerNextBtn, page, "Mobile Offer Step 3 Next CTA");
    await offerNextBtn.click();
    await expect(page.locator("#car-number-helper-text")).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 3 validation");

    await page.locator("#car-number").fill("123ABC");
    await offerNextBtn.click();

    // Step 4: details validation + layout + CTAs
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 4");
    await page.locator("#seat-count").fill("3");
    await offerNextBtn.click();
    await expect(page.getByText(/Vali algusaeg|Algusaeg on kohustuslik/i)).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 4 validation");

    await page.getByRole("button", { name: "Homme hommikul" }).click();
    await expectFitsViewportWidth(offerNextBtn, page, "Mobile Offer Step 4 Next CTA");
    await offerNextBtn.click();

    // Step 5: review + submit error banner visibility on mobile
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 5");
    const offerFinishBtn = page.getByRole("button", { name: "Lõpeta ja salvesta" });
    await offerFinishBtn.scrollIntoViewIfNeeded();
    await expectFitsViewportWidth(offerFinishBtn, page, "Mobile Offer Step 5 Finish CTA");
    await offerFinishBtn.click();

    const offerFeedback = page.getByTestId("wizard-submit-feedback");
    await expect(offerFeedback).toBeVisible();
    await expect(offerFeedback.getByRole("alert")).toContainText(
      "Serveri viga pakkumise salvestamisel."
    );
    await expectFitsViewportWidth(offerFeedback, page, "Mobile Offer error banner");
    await expectNoHorizontalOverflow(page, "Mobile Offer Step 5 error banner");

    // 2. Need creation wizard on 360x800 narrow viewport (all 4 steps + submit error banner)
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto("/transportneeds/create");

    // Step 1
    await expectNoHorizontalOverflow(page, "Mobile Need Step 1");
    const needNextBtn = page.getByRole("button", { name: "Järgmine" });
    await expectFitsViewportWidth(needNextBtn, page, "Mobile Need Step 1 Next CTA");
    await needNextBtn.click();
    await expect(page.locator("#city-helper-text")).toBeVisible();
    await page.locator("#city").fill("Pärnu");
    await page.locator("#address").fill("Rüütli 14");
    await needNextBtn.click();

    // Step 2
    await expectNoHorizontalOverflow(page, "Mobile Need Step 2");
    await expectFitsViewportWidth(needNextBtn, page, "Mobile Need Step 2 Next CTA");
    await page.locator("#city").fill("Viljandi");
    await page.locator("#address").fill("Lossi 5");
    await needNextBtn.click();

    // Step 3
    await expectNoHorizontalOverflow(page, "Mobile Need Step 3");
    await page.locator("#person-count").fill("2");
    await needNextBtn.click();
    await expect(page.getByText(/Vali algusaeg|Algusaeg on kohustuslik/i)).toBeVisible();
    await page.getByRole("button", { name: "Homme hommikul" }).click();
    await expectFitsViewportWidth(needNextBtn, page, "Mobile Need Step 3 Next CTA");
    await needNextBtn.click();

    // Step 4: review + submit error banner visibility
    await expectNoHorizontalOverflow(page, "Mobile Need Step 4");
    const needFinishBtn = page.getByRole("button", { name: "Lõpeta ja salvesta" });
    await needFinishBtn.scrollIntoViewIfNeeded();
    await expectFitsViewportWidth(needFinishBtn, page, "Mobile Need Step 4 Finish CTA");
    await needFinishBtn.click();

    const needFeedback = page.getByTestId("wizard-submit-feedback");
    await expect(needFeedback).toBeVisible();
    await expect(needFeedback.getByRole("alert")).toContainText("Vigane sõidusoovi sisend.");
    await expectFitsViewportWidth(needFeedback, page, "Mobile Need error banner");
    await expectNoHorizontalOverflow(page, "Mobile Need Step 4 error banner");

    const unexpectedConsoleErrors = consoleErrors.filter(
      (msg) => !msg.includes("500 (Internal Server Error)") && !msg.includes("400 (Bad Request)")
    );
    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(
      unexpectedConsoleErrors,
      `Console errors: ${unexpectedConsoleErrors.join("\n")}`
    ).toEqual([]);
  });

  test("profile list rows do not overlap action buttons or overflow on 320px mobile viewport", async ({
    page,
  }) => {
    const expectDisjointBoxes = async (
      first: ReturnType<Page["locator"]>,
      second: ReturnType<Page["locator"]>,
      label: string
    ) => {
      await expect(first, `${label}: first element missing`).toBeVisible();
      await expect(second, `${label}: second element missing`).toBeVisible();
      const boxA = await first.boundingBox();
      const boxB = await second.boundingBox();
      expect(boxA, `${label}: missing first bounding box`).not.toBeNull();
      expect(boxB, `${label}: missing second bounding box`).not.toBeNull();
      const separatedHorizontally =
        boxA!.x + boxA!.width <= boxB!.x + 1 || boxB!.x + boxB!.width <= boxA!.x + 1;
      const separatedVertically =
        boxA!.y + boxA!.height <= boxB!.y + 1 || boxB!.y + boxB!.height <= boxA!.y + 1;
      expect(
        separatedHorizontally || separatedVertically,
        `${label}: elements overlap (${JSON.stringify(boxA)} vs ${JSON.stringify(boxB)})`
      ).toBe(true);
    };

    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    const state = await setupAuthenticatedMockApi(page);
    state.vehicles.push({
      id: "veh-mobile-1",
      make: "Škoda",
      model: "Octavia Combi Style Plus",
      number: "999EST",
    });
    state.locations.push({
      id: "loc-mobile-1",
      country: "Eesti",
      province: "Harju maakond",
      city: "Tallinn",
      address: "A. H. Tammsaare tee 135a",
      description: "Kaubanduskeskuse peasissepääsu juures",
    });

    await page.route("**/api/v1/Account/Sessions**", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            {
              id: "sess-1",
              deviceName: "Chrome Mobile on Samsung Galaxy S24 Ultra",
              createdAt: "2026-12-08T01:00:00Z",
              expiresAt: "2027-03-08T01:00:00Z",
              isCurrent: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
        }),
      });
    });

    await page.route("**/api/v1/Account/Blocks**", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            {
              id: "blk-1",
              blockedUserId: "user-blocked-1",
              firstName: "Kristjan-Johannes",
              lastName: "Õunapuu-Võhma",
              createdAt: "2026-12-07T10:00:00Z",
              hasUpcomingAcceptedRide: false,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
        }),
      });
    });

    await page.route("**/api/v1/Alerts/*/matches**", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            {
              id: "offer-match-mobile-1",
              startLocationCity: "Kuressaare",
              destinationLocationCity: "Kohtla-Järve",
              personSeatCount: 3,
              remainingSeatCount: 2,
              price: 18,
              isTransportNeed: false,
              startAt: "2027-05-10T10:00:00Z",
              createdAt: "2026-12-09T00:00:00Z",
              userCanView: true,
            },
          ],
          page: 1,
          pageSize: 20,
          totalCount: 1,
          totalPages: 1,
        }),
      });
    });

    await page.route("**/api/v1/Alerts?**", async (route) => {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: [
            {
              id: "alert-mobile-1",
              adType: "Offer",
              originCity: "Kuressaare",
              destinationCity: "Kohtla-Järve",
              matchingActiveCount: 1,
              isActive: true,
              createdAt: "2026-12-08T00:00:00Z",
            },
          ],
          page: 1,
          pageSize: 50,
          totalCount: 1,
          totalPages: 1,
        }),
      });
    });

    await seedAuthInBrowser(page);
    await page.setViewportSize({ width: 320, height: 740 });

    // 1. ActiveSessionsSection on account tab
    await page.goto("/account/profile");
    const sessionTitle = page.getByText("Chrome Mobile on Samsung Galaxy S24 Ultra");
    const revokeBtn = page.getByRole("button", { name: /^Tühista seanss$/i });
    await expectDisjointBoxes(sessionTitle, revokeBtn, "ActiveSessions row");
    await expectFitsViewportWidth(revokeBtn, page, "ActiveSessions revoke CTA");
    await expectNoHorizontalOverflow(page, "Profile account tab (320px)");

    // 2. SavedVehiclesSection
    await page.goto("/account/profile?tab=vehicles");
    const vehicleTitle = page.getByText("Škoda Octavia Combi Style Plus");
    const editVehicleBtn = page.getByRole("button", {
      name: /Muuda Škoda Octavia Combi Style Plus/i,
    });
    const deleteVehicleBtn = page.getByRole("button", {
      name: /Kustuta Škoda Octavia Combi Style Plus/i,
    });
    await expectDisjointBoxes(vehicleTitle, editVehicleBtn, "SavedVehicles edit icon");
    await expectDisjointBoxes(vehicleTitle, deleteVehicleBtn, "SavedVehicles delete icon");
    await expectDisjointBoxes(editVehicleBtn, deleteVehicleBtn, "SavedVehicles icon pair");
    await expectFitsViewportWidth(deleteVehicleBtn, page, "SavedVehicles delete CTA");
    await expectNoHorizontalOverflow(page, "Profile vehicles tab (320px)");

    // 3. SavedLocationsSection
    await page.goto("/account/profile?tab=locations");
    const locationTitle = page.getByText("Tallinn, A. H. Tammsaare tee 135a");
    const editLocationBtn = page.getByRole("button", {
      name: /Muuda Tallinn, A\. H\. Tammsaare tee 135a/i,
    });
    const deleteLocationBtn = page.getByRole("button", {
      name: /Kustuta Tallinn, A\. H\. Tammsaare tee 135a/i,
    });
    await expectDisjointBoxes(locationTitle, editLocationBtn, "SavedLocations edit icon");
    await expectDisjointBoxes(locationTitle, deleteLocationBtn, "SavedLocations delete icon");
    await expectDisjointBoxes(editLocationBtn, deleteLocationBtn, "SavedLocations icon pair");
    await expectFitsViewportWidth(deleteLocationBtn, page, "SavedLocations delete CTA");
    await expectNoHorizontalOverflow(page, "Profile locations tab (320px)");

    // 4. BlockedUsersSection
    await page.goto("/account/profile?tab=blocks");
    const blockedTitle = page.getByText("Kristjan-Johannes Õunapuu-Võhma");
    const unblockBtn = page.getByRole("button", { name: /Eemalda blokeering/i });
    await expectDisjointBoxes(blockedTitle, unblockBtn, "BlockedUsers row");
    await expectFitsViewportWidth(unblockBtn, page, "BlockedUsers unblock CTA");
    await expectNoHorizontalOverflow(page, "Profile blocks tab (320px)");

    // 5. SavedAlertsSection matches dialog
    await page.goto("/account/profile?tab=alerts");
    await page.getByRole("button", { name: /Vaata sobivaid vasteid \(1\)/i }).click();
    const matchesDialog = page.getByRole("dialog");
    const matchRoute = matchesDialog
      .getByRole("listitem")
      .getByText("Kuressaare → Kohtla-Järve", { exact: true });
    const matchDetails = matchesDialog.getByRole("listitem").getByText(/18 € · 2 kohta/i);
    const viewMatchLink = matchesDialog.getByRole("link", { name: /^Vaata$/i });
    await expectDisjointBoxes(matchRoute, viewMatchLink, "SavedAlerts matches dialog route");
    await expectDisjointBoxes(matchDetails, viewMatchLink, "SavedAlerts matches dialog details");
    await expectFitsViewportWidth(viewMatchLink, page, "SavedAlerts matches view CTA");
    await expectNoHorizontalOverflow(page, "Profile alerts matches dialog (320px)");

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });
});
