import { expect, Page, test } from "@playwright/test";
import {
  attachErrorTrackers,
  createMockJwt,
  expectFitsViewportWidth,
  expectNoHorizontalOverflow,
  mockExternalAssets,
} from "./helpers";

const MOCK_NEEDS = [
  {
    id: "11111111-1111-1111-1111-111111111111",
    startLocationCity: "Paide",
    destinationLocationCity: "Põltsamaa",
    startLatitude: 58.8856,
    startLongitude: 25.5572,
    destinationLatitude: 58.6525,
    destinationLongitude: 25.9706,
    personSeatCount: 2,
    price: 6,
    isTransportNeed: true,
    startAt: "2027-05-10T09:00:00Z",
    createdAt: "2026-12-01T08:00:00Z",
    userCanView: false,
  },
];

const MOCK_OFFERS = [
  {
    id: "22222222-2222-2222-2222-222222222222",
    startLocationCity: "Tallinn",
    destinationLocationCity: "Tartu",
    startLatitude: 59.437,
    startLongitude: 24.7536,
    destinationLatitude: 58.378,
    destinationLongitude: 26.729,
    personSeatCount: 3,
    price: 12,
    isTransportNeed: false,
    startAt: "2027-05-11T10:30:00Z",
    createdAt: "2026-12-01T09:00:00Z",
    userCanView: false,
  },
];

const MOCK_FAQS = [
  {
    id: "33333333-3333-3333-3333-333333333333",
    question: "Kuidas Tahan Küüti platvorm töötab?",
    answer: "Loo konto, sirvi sõite või lisa oma kuulutus.",
  },
];

async function mockApiAndTiles(page: Page) {
  await mockExternalAssets(page);

  await page.route("**/api/v1/**", async (route) => {
    const url = route.request().url();
    if (url.includes("/Transports/Latest")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([...MOCK_NEEDS, ...MOCK_OFFERS]),
      });
      return;
    }
    if (url.includes("/TransportNeeds")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: MOCK_NEEDS,
          page: 1,
          pageSize: 10,
          totalCount: MOCK_NEEDS.length,
          totalPages: 1,
        }),
      });
      return;
    }
    if (url.includes("/TransportOffers/")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          id: "22222222-2222-2222-2222-222222222222",
          userId: "user-offer-1",
          availableSeatCount: 3,
          remainingSeatCount: 3,
          price: 12,
          isAd: true,
          isOwner: false,
          contactUnlocked: false,
          startAt: "2027-05-11T10:30:00Z",
          createdAt: "2026-12-01T09:00:00Z",
          startLocation: { country: "Estonia", city: "Tallinn", address: null },
          destinationLocation: { country: "Estonia", city: "Tartu", address: null },
          vehicle: { make: "Skoda", model: "Octavia", number: null },
          poster: {
            firstName: "Jaan",
            lastName: null,
            email: null,
            phoneNumber: null,
            contactUnlocked: false,
            emailConfirmed: true,
            reviewCount: 0,
          },
        }),
      });
      return;
    }
    if (url.includes("/TransportOffers")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          items: MOCK_OFFERS,
          page: 1,
          pageSize: 10,
          totalCount: MOCK_OFFERS.length,
          totalPages: 1,
        }),
      });
      return;
    }
    if (url.includes("/Account/ConfirmEmail")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({ messages: ["Sinu e-maili aadress on kinnitatud."] }),
      });
      return;
    }
    if (url.includes("/Users/user-offer-1/public-profile")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          id: "user-offer-1",
          firstName: "Jaan",
          memberSince: "2025-11-15T10:00:00Z",
          emailConfirmed: true,
          completedRidesCount: 8,
          driverCompletedRidesCount: 6,
          passengerCompletedRidesCount: 2,
          acceptedCancellationCount: 0,
          lateCancellationCount: 0,
          reliableCompletionRatePercent: 100,
          medianResponseMinutes: 12,
          noShowCount: 0,
          averageRating: 4.9,
          reviewCount: 1,
          recentReviews: {
            items: [
              {
                id: "rev-e2e-1",
                transportId: "tr-e2e-rev-1",
                reviewerId: "pas-e2e-1",
                reviewerName: "Liis",
                revieweeId: "user-offer-1",
                revieweeRole: "Driver",
                originCity: "Tallinn",
                destinationCity: "Tartu",
                rating: 5,
                comment: "Väga täpne juht!",
                isPublished: true,
                publishedAt: "2026-12-01T12:00:00Z",
                createdAt: "2026-12-01T12:00:00Z",
              },
            ],
            page: 1,
            pageSize: 10,
            totalCount: 1,
            totalPages: 1,
            hasMore: false,
          },
        }),
      });
      return;
    }
    if (url.includes("/Faq")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify(MOCK_FAQS),
      });
      return;
    }
    if (url.includes("/TripShares/demo-safety-token")) {
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify({
          originCity: "Tallinn",
          destinationCity: "Tartu",
          stopCities: ["Mäo"],
          startAt: "2027-05-11T10:30:00Z",
          status: "Accepted",
          driverFirstName: "Jaan",
          vehicleMake: "Skoda",
          vehicleModel: "Octavia",
          vehiclePlate: "777XYZ",
          expiresAtUtc: "2027-05-12T10:30:00Z",
        }),
      });
      return;
    }
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify([]),
    });
  });
}

test.describe("RideShare browser click-through smoke suite", () => {
  test("desktop click-through across all primary views, i18n, and Light/Dark mode has zero runtime errors", async ({
    page,
    isMobile,
  }) => {
    test.skip(
      isMobile,
      "Desktop top-bar click-through; mobile drawer and layout smoke tests cover mobile viewports"
    );
    const pageErrors: string[] = [];
    const consoleErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));
    page.on("console", (msg) => {
      if (msg.type() === "error") {
        consoleErrors.push(msg.text());
      }
    });

    await mockApiAndTiles(page);
    await page.goto("/");

    // Home renders brand, hero banner, latest listings, and footer
    await expect(page.getByRole("heading", { name: "Tahan Küüti" })).toBeVisible();
    await expect(page.locator("p", { hasText: "Paide" })).toBeVisible();
    await expect(page.locator("p", { hasText: "Põltsamaa" })).toBeVisible();
    await expect(page.getByText("rideshare@info.ee")).toBeVisible();

    // Language switcher ET -> EN -> UK -> RU -> ET without reload
    await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
    await expect(page.getByRole("link", { name: "Ride requests" })).toBeVisible();
    await expect(page.getByRole("link", { name: "Ride offers" })).toBeVisible();
    await page.getByRole("button", { name: "Switch to Ukrainian" }).click();
    await expect(page.getByRole("link", { name: "Запити поїздок" })).toBeVisible();
    await page.getByRole("button", { name: "Перемкнути на російську" }).click();
    await expect(page.getByRole("link", { name: "Запросы поездок" })).toBeVisible();
    await page.getByRole("button", { name: "Переключить на эстонский" }).click();
    await expect(page.getByRole("link", { name: "Soovid" })).toBeVisible();

    // Theme toggle Light <-> Dark
    await page.getByRole("button", { name: "Lülitu tumedale režiimile" }).click();
    await expect
      .poll(() => page.evaluate(() => document.documentElement.dataset.theme))
      .toBe("dark");
    await page.getByRole("button", { name: "Lülitu heledale režiimile" }).click();
    await expect
      .poll(() => page.evaluate(() => document.documentElement.dataset.theme))
      .toBe("light");

    // Browse Needs + Map + Corridor filters
    await page.getByRole("link", { name: "Soovid" }).click();
    await expect(page.getByRole("heading", { name: "Soovid" })).toBeVisible();
    await expect(page.getByRole("region", { name: "Sõitude kaart" })).toBeVisible();
    await page.getByRole("button", { name: /Rohkem filtreid/i }).click();
    await expect(page.getByLabel(/Maks\. kõrvalepõige/i)).toBeVisible();

    // Browse Offers + Map + Route polyline & card selection in Light and Dark mode
    await page.getByRole("link", { name: "Pakkumised" }).click();
    await expect(page.getByRole("heading", { name: "Pakkumised" })).toBeVisible();
    await expect(page.locator("p", { hasText: "Tallinn" })).toBeVisible();
    const offersMap = page.getByRole("region", { name: "Sõitude kaart" });
    await expect(offersMap).toBeVisible();
    await expect(offersMap.locator(".leaflet-overlay-pane svg path").first()).toBeVisible();

    await page.locator("p", { hasText: "Tallinn" }).click();
    await expect(page.getByText("Tallinn → Tartu")).toBeVisible();
    await expect(page.getByText(/~\d+ km \(otse \d+ km\) · ~2 h \d+ min/)).toBeVisible();

    await page.getByRole("button", { name: "Lülitu tumedale režiimile" }).click();
    await expect(page.getByText("Tallinn → Tartu")).toBeVisible();
    await page.getByRole("button", { name: "Lülitu heledale režiimile" }).click();

    // Guest can open public ride detail preview, inspect inline trust & reviews, open public profile, and see sign-in CTA
    await page.getByRole("link", { name: "Vaata" }).first().click();
    await expect(page.getByText("Skoda Octavia")).toBeVisible();
    await expect(page.getByRole("link", { name: "Jaan" })).toHaveAttribute(
      "href",
      "/users/user-offer-1"
    );
    await expect(page.getByRole("link", { name: "Logi sisse, et kohta küsida" })).toBeVisible();

    await page.getByRole("button", { name: "Usaldus ja hinnangud" }).click();
    await expect(page.getByText("Väga täpne juht!")).toBeVisible();
    await expect(page.getByText("15.11.2025")).toBeVisible();

    await page.getByRole("link", { name: "Vaata kogu profiili" }).click();
    await expect(page.getByRole("heading", { name: "Jaan" })).toBeVisible();
    await expect(page.getByText("Väga täpne juht!")).toBeVisible();

    // FAQ
    await page.getByRole("link", { name: "KKK" }).click();
    await expect(page.getByRole("heading", { name: /Korduma kippuvad küsimused/i })).toBeVisible();
    await page.getByText("Kuidas Tahan Küüti platvorm töötab?").click();
    await expect(page.getByText("Loo konto, sirvi sõite või lisa oma kuulutus.")).toBeVisible();

    // Login, Forgot Password, Reset Password & Register
    await page.locator("header").getByRole("link", { name: "Logi sisse" }).click();
    await expect(page.getByRole("heading", { name: "Logi sisse" })).toBeVisible();
    await expect(page.getByLabel(/E-mail/i)).toBeVisible();

    await page.getByRole("link", { name: "Unustasid parooli?" }).click();
    await expect(page.getByRole("heading", { name: "Unustatud parool" })).toBeVisible();
    await expect(page.getByLabel(/E-mail/i)).toBeVisible();

    await page.goto("/identity/reset-password?email=test@rideshare.ee&token=demo-token");
    await expect(page.getByRole("heading", { name: "Lähtesta parool" })).toBeVisible();
    await expect(page.getByLabel(/Uus parool/i)).toBeVisible();

    await page.goto("/identity/confirm-email?email=test@rideshare.ee&token=demo-token");
    await expect(page.getByRole("heading", { name: "Kinnita e-mail" })).toBeVisible();
    await expect(page.getByText(/Sinu e-maili aadress on kinnitatud/i)).toBeVisible();

    await page.locator("header").getByRole("link", { name: "Registreeru" }).click();
    await expect(page.getByRole("heading", { name: "Registreeru" })).toBeVisible();
    await expect(page.getByLabel(/Eesnimi/i)).toBeVisible();
    await expect(page.getByRole("link", { name: /kasutustingimustega/i })).toHaveAttribute(
      "href",
      "/terms"
    );
    await expect(page.getByRole("link", { name: /privaatsuspoliitikaga/i })).toHaveAttribute(
      "href",
      "/privacy"
    );

    // Legal pages via Footer in ET & EN
    await page.locator("footer").getByRole("link", { name: "Privaatsuspoliitika" }).click();
    await expect(page.getByRole("heading", { name: "Privaatsuspoliitika" })).toBeVisible();
    await page.locator("footer").getByRole("link", { name: "Kasutustingimused" }).click();
    await expect(page.getByRole("heading", { name: "Kasutustingimused" })).toBeVisible();

    await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
    await expect(page.getByRole("heading", { name: "Terms of Use" })).toBeVisible();
    await page.locator("footer").getByRole("link", { name: "Privacy Policy" }).click();
    await expect(page.getByRole("heading", { name: "Privacy Policy" })).toBeVisible();
    await page.getByRole("button", { name: "Switch to Estonian" }).click();

    // Public trip safety card route (/trip/:token) in ET and EN
    await page.goto("/trip/demo-safety-token");
    await expect(page.getByRole("heading", { name: "Sõidu turvakaart" })).toBeVisible();
    await expect(page.getByText("Tallinn → Tartu")).toBeVisible();
    await expect(page.getByText("Skoda Octavia (777XYZ)")).toBeVisible();
    await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
    await expect(page.getByRole("heading", { name: "Trip Safety Card" })).toBeVisible();
    await page.getByRole("button", { name: "Switch to Estonian" }).click();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("mobile viewport drawer and List/Map toggle work with zero runtime errors", async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    const consoleErrors: string[] = [];
    page.on("pageerror", (err) => pageErrors.push(err.message));
    page.on("console", (msg) => {
      if (msg.type() === "error") {
        consoleErrors.push(msg.text());
      }
    });

    await page.setViewportSize({ width: 390, height: 844 });
    await mockApiAndTiles(page);
    await page.goto("/transportoffers");
    await expectNoHorizontalOverflow(page, "Mobile offers list");

    // Open mobile navigation drawer
    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await expect(page.getByRole("link", { name: "Avaleht" })).toBeVisible();
    await page.keyboard.press("Escape");

    // Switch mobile view from List to Map and back
    await expectFitsViewportWidth(page.getByRole("button", { name: "Kaart" }), page, "Map toggle");
    await page.getByRole("button", { name: "Kaart" }).click();
    await expect(page.getByRole("region", { name: "Sõitude kaart" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile offers map");
    await page.getByRole("button", { name: "Nimekiri" }).click();
    await expect(page.locator("p", { hasText: "Tallinn" })).toBeVisible();
    await expectFitsViewportWidth(
      page.getByRole("link", { name: "Vaata" }).first(),
      page,
      "Mobile offer card CTA"
    );

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("mobile click-through across primary public views checks overflow, primary CTAs, and error banners", async ({
    page,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await page.setViewportSize({ width: 375, height: 812 });
    await mockApiAndTiles(page);

    // Mock 401 on login to verify error banner visibility on mobile
    await page.route("**/api/v1/Account/Login", async (route) => {
      await route.fulfill({
        status: 401,
        contentType: "application/json",
        body: JSON.stringify({ messages: ["Vale e-mail või parool."] }),
      });
    });

    // Home: no horizontal overflow, primary CTAs fit, identical-route validation banner is visible
    await page.goto("/");
    await expect(page.getByRole("heading", { name: "Tahan Küüti" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Home");
    await expectFitsViewportWidth(
      page.getByRole("link", { name: "Logi sisse" }).first(),
      page,
      "Mobile Home login CTA"
    );
    await expectFitsViewportWidth(
      page.getByRole("link", { name: "Registreeru" }).first(),
      page,
      "Mobile Home register CTA"
    );
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Otsi" }),
      page,
      "Mobile Home search CTA"
    );

    await page.locator("#home-route-origin").fill("Tallinn");
    await page.locator("#home-route-destination").fill("Tallinn");
    await page.getByRole("button", { name: "Otsi" }).click();
    const homeErrorAlert = page.getByRole("alert");
    await expectFitsViewportWidth(homeErrorAlert, page, "Mobile Home identical-route alert");
    await expectNoHorizontalOverflow(page, "Mobile Home with error banner");

    // Navigate via mobile drawer to Needs, Offers, Ride Detail, and Public Profile
    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await page.getByRole("link", { name: "Soovid" }).click();
    await expect(page.getByRole("heading", { name: "Soovid" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Needs");
    await expectFitsViewportWidth(
      page.getByRole("link", { name: "Vaata" }).first(),
      page,
      "Mobile Needs card CTA"
    );

    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await page.getByRole("link", { name: "Pakkumised" }).click();
    await expect(page.getByRole("heading", { name: "Pakkumised" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Offers");

    await page.getByRole("link", { name: "Vaata" }).first().click();
    await expect(page.getByText("Skoda Octavia")).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Ride Detail");
    await expectFitsViewportWidth(
      page.getByRole("link", { name: "Logi sisse, et kohta küsida" }),
      page,
      "Mobile Ride Detail CTA"
    );

    await page.getByRole("link", { name: "Jaan" }).click();
    await expect(page.getByRole("heading", { name: "Jaan" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Public Profile");

    // Login: empty validation + 401 backend error banner visible without overflow
    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await page.getByRole("link", { name: "Logi sisse" }).click();
    await expect(page.getByRole("heading", { name: "Logi sisse" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Login");
    const loginSubmitBtn = page.getByRole("button", { name: "Logi sisse" });
    await expectFitsViewportWidth(loginSubmitBtn, page, "Mobile Login CTA");

    await loginSubmitBtn.click();
    await expect(page.getByText(/Sisesta korrektne e-posti aadress|E-mail/i).first()).toBeVisible();
    await page.locator("#login-email").fill("mari@rideshare.ee");
    await page.locator("#login-password").fill("WrongPassword1!");
    await loginSubmitBtn.click();
    const loginErrorText = page.getByText("Vale e-mail või parool.");
    await expectFitsViewportWidth(loginErrorText, page, "Mobile Login error banner");
    await expectNoHorizontalOverflow(page, "Mobile Login with error banner");

    // Register, FAQ, Legal, and Trip Safety Card
    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await page.getByRole("link", { name: "Registreeru" }).click();
    await expect(page.getByRole("heading", { name: "Registreeru" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Register");
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Registreeru" }),
      page,
      "Mobile Register CTA"
    );

    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await page.getByRole("link", { name: "KKK" }).click();
    await expect(page.getByRole("heading", { name: /Korduma kippuvad küsimused/i })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile FAQ");

    await page.goto("/trip/demo-safety-token");
    await expect(page.getByRole("heading", { name: "Sõidu turvakaart" })).toBeVisible();
    await expectNoHorizontalOverflow(page, "Mobile Trip Safety Card");

    const unexpectedConsoleErrors = consoleErrors.filter(
      (msg) => !msg.includes("401 (Unauthorized)")
    );
    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(
      unexpectedConsoleErrors,
      `Console errors: ${unexpectedConsoleErrors.join("\n")}`
    ).toEqual([]);
  });

  test("ErrorBoundary catches stale chunk failures in Light/Dark mode with ET/EN and recovers", async ({
    page,
    isMobile,
  }) => {
    await mockApiAndTiles(page);

    let blockFaqChunk = true;
    await page.route("**/assets/FaqIndex-*.js", async (route) => {
      if (blockFaqChunk) {
        await route.fulfill({ status: 404, contentType: "text/plain", body: "Not Found" });
        return;
      }
      await route.continue();
    });

    await page.goto("/");
    if (isMobile) {
      await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    }
    await page.getByRole("link", { name: "KKK" }).click();

    const alert = page.getByRole("alert");
    await expect(alert).toBeVisible();
    await expect(alert).toContainText("Rakendusest on saadaval uus versioon");
    await expectNoHorizontalOverflow(page, "ErrorBoundary fallback");
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Laadi uuesti" }),
      page,
      "ErrorBoundary reload CTA"
    );
    await expectFitsViewportWidth(
      page.getByRole("button", { name: "Tagasi avalehele" }),
      page,
      "ErrorBoundary back-home CTA"
    );

    // Language switch ET -> EN works on the error fallback
    await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
    await expect(alert).toContainText("A new version of the app is available");
    await expect(page.getByRole("button", { name: "Reload" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Back to home" })).toBeVisible();

    // Theme toggle Light <-> Dark works on the error fallback
    await page.getByRole("button", { name: "Switch to dark mode" }).click();
    await expect
      .poll(() => page.evaluate(() => document.documentElement.dataset.theme))
      .toBe("dark");
    await page.getByRole("button", { name: "Switch to light mode" }).click();

    // Back to home recovers to the home page
    await page.getByRole("button", { name: "Back to home" }).click();
    await expect(page.getByRole("heading", { name: "Tahan Küüti" })).toBeVisible();
    await expect(page.getByRole("alert")).toHaveCount(0);

    // Reload recovers once the new chunk is available
    await page.goto("/faq");
    await expect(page.getByRole("alert")).toBeVisible();
    blockFaqChunk = false;
    await page.getByRole("button", { name: "Reload" }).click();
    await expect(
      page.getByRole("heading", { name: "Frequently Asked Questions (FAQ)" })
    ).toBeVisible();
  });

  test("authenticated Messages inbox renders split-pane on desktop and stacked navigation on mobile with zero runtime errors", async ({
    page,
    isMobile,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await mockExternalAssets(page);

    const mockToken = createMockJwt({
      sub: "user-me-1",
      exp: Math.floor(Date.now() / 1000) + 3600,
    });

    await page.addInitScript((token) => {
      window.localStorage.setItem(
        "rideshare_auth",
        JSON.stringify({ token, firstname: "Mari", lastname: "Mets" })
      );
    }, mockToken);

    const mockConversations = {
      items: [
        {
          transportId: "tr-e2e-1",
          targetAdId: "offer-e2e-1",
          targetAdType: "Offer",
          role: "Passenger",
          matchStatus: "Accepted",
          originCity: "Tallinn",
          destinationCity: "Tartu",
          startAt: "2027-06-01T09:00:00Z",
          counterpartUserId: "driver-e2e-1",
          counterpartName: "Kalle Kivi",
          lastMessagePreview: "Kohtume Balti jaamas",
          lastMessageAt: "2026-12-10T10:00:00Z",
          lastMessageSenderId: "driver-e2e-1",
          lastActivityAt: "2026-12-10T10:00:00Z",
          unreadCount: 1,
          isReadOnly: false,
          isBlocked: false,
          matchCreatedAt: "2026-12-10T08:00:00Z",
        },
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1,
      hasMore: false,
      totalUnreadCount: 1,
    };

    await page.route("**/api/v1/**", async (route) => {
      const url = route.request().url();
      const method = route.request().method();
      if (url.includes("/Transports/conversations")) {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify(mockConversations),
        });
        return;
      }
      if (url.includes("/Transports/tr-e2e-1/messages/read") && method === "POST") {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({ markedCount: 1 }),
        });
        return;
      }
      if (url.includes("/Transports/tr-e2e-1/messages")) {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({
            items: [
              {
                id: "msg-e2e-1",
                transportId: "tr-e2e-1",
                senderId: "driver-e2e-1",
                senderName: "Kalle Kivi",
                content: "Kohtume Balti jaamas",
                createdAt: "2026-12-10T10:00:00Z",
                readAt: null,
                isOwnMessage: false,
              },
            ],
            hasMore: false,
          }),
        });
        return;
      }
      if (url.includes("/Notifications")) {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({
            items: [],
            unreadCount: 0,
            page: 1,
            pageSize: 30,
            totalCount: 0,
            totalPages: 0,
            hasMore: false,
          }),
        });
        return;
      }
      await route.fulfill({
        status: 200,
        contentType: "application/json",
        body: JSON.stringify([]),
      });
    });

    await page.goto("/messages");
    await expect(page.getByRole("heading", { name: "Sõnumid" })).toBeVisible();
    if (isMobile) {
      await expectNoHorizontalOverflow(page, "Messages mobile list");
      await page.getByText("Kalle Kivi").first().click();
      await expect(page.getByRole("heading", { name: "Vestlus: Kalle Kivi" })).toBeVisible();
      await expect(page.getByText("Kohtume Balti jaamas").locator("visible=true")).toBeVisible();
      await expectNoHorizontalOverflow(page, "Messages mobile thread");
      await page.getByRole("button", { name: "Kõik vestlused" }).click();
      await expect(page.getByText("Kalle Kivi").first()).toBeVisible();
    } else {
      await expect(page.getByRole("heading", { name: "Vestlus: Kalle Kivi" })).toBeVisible();
      await expect(page.getByText("Kohtume Balti jaamas").first()).toBeVisible();

      // Mobile stacked view: back button returns to list
      await page.setViewportSize({ width: 390, height: 844 });
      await expectNoHorizontalOverflow(page, "Messages mobile stacked");
      await page.getByRole("button", { name: "Kõik vestlused" }).click();
      await expect(page.getByText("Kalle Kivi").first()).toBeVisible();
    }

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  for (const viewportWidth of [360, 375]) {
    test(`ResponsiveAppBar renders without horizontal overflow on ${viewportWidth}px viewport (unauthenticated and authenticated)`, async ({
      page,
    }) => {
      const { pageErrors, consoleErrors } = attachErrorTrackers(page);
      await mockApiAndTiles(page);

      const assertHeaderFitsViewport = async (authenticated: boolean) => {
        const header = page.locator("header");
        await expect(header).toBeVisible();

        const overflow = await page.evaluate(() => {
          const headerEl = document.querySelector("header");
          const toolbarEl = headerEl?.querySelector(".MuiToolbar-root");
          return {
            docOverflow: document.documentElement.scrollWidth > window.innerWidth,
            docScrollWidth: document.documentElement.scrollWidth,
            innerWidth: window.innerWidth,
            headerOverflow: headerEl ? headerEl.scrollWidth > headerEl.clientWidth : true,
            toolbarOverflow: toolbarEl ? toolbarEl.scrollWidth > toolbarEl.clientWidth : true,
          };
        });
        expect(overflow.docOverflow, JSON.stringify(overflow)).toBe(false);
        expect(overflow.headerOverflow, JSON.stringify(overflow)).toBe(false);
        expect(overflow.toolbarOverflow, JSON.stringify(overflow)).toBe(false);

        const controls = [
          page.getByRole("button", { name: "Ava navigeerimismenüü" }),
          page.getByRole("button", { name: /Lülitu (tumedale|heledale) režiimile/i }),
          page.getByRole("button", { name: "Lülitu eesti keelele" }),
          page.getByRole("button", { name: "Lülitu inglise keelele" }),
          page.getByRole("button", { name: "Lülitu ukraina keelele" }),
          page.getByRole("button", { name: "Lülitu vene keelele" }),
        ];
        if (authenticated) {
          controls.push(header.getByRole("button", { name: /Teavitused/i }));
        }

        for (const control of controls) {
          await expect(control).toBeVisible();
          const box = await control.boundingBox();
          expect(box).not.toBeNull();
          expect(box!.x).toBeGreaterThanOrEqual(0);
          expect(box!.x + box!.width).toBeLessThanOrEqual(viewportWidth);
        }
      };

      await page.setViewportSize({ width: viewportWidth, height: 800 });
      await page.goto("/");
      await assertHeaderFitsViewport(false);

      const mockToken = createMockJwt({
        sub: "user-me-1",
        exp: Math.floor(Date.now() / 1000) + 3600,
      });
      await page.addInitScript((token) => {
        window.localStorage.setItem(
          "rideshare_auth",
          JSON.stringify({ token, firstname: "Mari", lastname: "Mets" })
        );
      }, mockToken);
      await page.route("**/api/v1/Notifications**", async (route) => {
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify({
            items: [],
            unreadCount: 2,
            page: 1,
            pageSize: 30,
            totalCount: 0,
            totalPages: 0,
            hasMore: false,
          }),
        });
      });

      await page.goto("/");
      await assertHeaderFitsViewport(true);

      expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
      expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
    });
  }

  for (const viewportWidth of [360, 480, 1280]) {
    test(`Offer and Need wizards render AddStepper and SummaryLine without overlap or clipping at ${viewportWidth}px in ET and EN`, async ({
      page,
    }) => {
      const { pageErrors, consoleErrors } = attachErrorTrackers(page);
      await mockExternalAssets(page);

      const mockToken = createMockJwt({
        sub: "user-me-1",
        exp: Math.floor(Date.now() / 1000) + 3600,
      });

      await page.addInitScript((token) => {
        window.localStorage.setItem(
          "rideshare_auth",
          JSON.stringify({ token, firstname: "Mari", lastname: "Mets" })
        );
      }, mockToken);

      await page.route("**/api/v1/**", async (route) => {
        const url = route.request().url();
        if (url.includes("/Locations")) {
          await route.fulfill({
            status: 200,
            contentType: "application/json",
            body: JSON.stringify({
              items: [
                {
                  id: "loc-1",
                  country: "Estonia",
                  city: "Tallinn",
                  address: "Viru väljak 1",
                  latitude: 59.437,
                  longitude: 24.7536,
                },
                {
                  id: "loc-2",
                  country: "Estonia",
                  city: "Tartu",
                  address: "Raekoja plats 1",
                  latitude: 58.378,
                  longitude: 26.729,
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 2,
              totalPages: 1,
              hasMore: false,
            }),
          });
          return;
        }
        if (url.includes("/Vehicles")) {
          await route.fulfill({
            status: 200,
            contentType: "application/json",
            body: JSON.stringify({
              items: [
                {
                  id: "veh-1",
                  make: "Skoda",
                  model: "Octavia",
                  color: "Blue",
                  defaultSeatCount: 3,
                  number: "123ABC",
                },
              ],
              page: 1,
              pageSize: 50,
              totalCount: 1,
              totalPages: 1,
              hasMore: false,
            }),
          });
          return;
        }
        if (
          url.includes("/Notifications") ||
          url.includes("/TransportOffers") ||
          url.includes("/TransportNeeds") ||
          url.includes("/Transports/conversations")
        ) {
          await route.fulfill({
            status: 200,
            contentType: "application/json",
            body: JSON.stringify({
              items: [],
              unreadCount: 0,
              totalUnreadCount: 0,
              page: 1,
              pageSize: 30,
              totalCount: 0,
              totalPages: 0,
              hasMore: false,
            }),
          });
          return;
        }
        await route.fulfill({
          status: 200,
          contentType: "application/json",
          body: JSON.stringify([]),
        });
      });

      const assertStepperAndSummaryLayout = async (expectedSteps: number, isNarrow: boolean) => {
        const layoutReport = await page.evaluate(
          ({ stepCount, narrow }) => {
            const docOverflow = document.documentElement.scrollWidth > window.innerWidth;
            const card = document.querySelector(".MuiCard-root");
            const cardRect = card?.getBoundingClientRect();
            const cardOverflow = card ? card.scrollWidth > card.clientWidth + 1 : true;

            const labels = Array.from(document.querySelectorAll(".MuiStepLabel-label"));
            const stepBoxes = labels.map((el) => {
              const stepEl = el.closest(".MuiStep-root");
              const rect = el.getBoundingClientRect();
              const stepRect = stepEl?.getBoundingClientRect();
              return {
                text: el.textContent ?? "",
                rect: {
                  left: rect.left,
                  right: rect.right,
                  top: rect.top,
                  bottom: rect.bottom,
                  width: rect.width,
                  height: rect.height,
                },
                scrollWidth: el.scrollWidth,
                clientWidth: el.clientWidth,
                clippedByCard:
                  !cardRect || rect.left < cardRect.left - 1 || rect.right > cardRect.right + 1,
                overflowsStep:
                  !stepRect || rect.left < stepRect.left - 1 || rect.right > stepRect.right + 1,
              };
            });

            const stepOverlaps: Array<{ a: string; b: string }> = [];
            for (let i = 0; i < stepBoxes.length; i++) {
              for (let j = i + 1; j < stepBoxes.length; j++) {
                const a = stepBoxes[i].rect;
                const b = stepBoxes[j].rect;
                const overlapX = a.left < b.right - 1 && a.right > b.left + 1;
                const overlapY = a.top < b.bottom - 1 && a.bottom > b.top + 1;
                if (overlapX && overlapY) {
                  stepOverlaps.push({ a: stepBoxes[i].text, b: stepBoxes[j].text });
                }
              }
            }

            const summaryRows = Array.from(document.querySelectorAll(".MuiList-root > li"))
              .map((li) => {
                const items = li.querySelectorAll(".MuiGrid-item");
                if (items.length !== 2) return null;
                const labelEl = items[0].querySelector("p");
                const valueEl = items[1].querySelector("p");
                if (!labelEl || !valueEl) return null;
                const liRect = li.getBoundingClientRect();
                const lRect = labelEl.getBoundingClientRect();
                const vRect = valueEl.getBoundingClientRect();
                const overlapX = lRect.left < vRect.right - 1 && lRect.right > vRect.left + 1;
                const overlapY = lRect.top < vRect.bottom - 1 && lRect.bottom > vRect.top + 1;
                return {
                  label: labelEl.textContent ?? "",
                  value: valueEl.textContent ?? "",
                  overlaps: overlapX && overlapY,
                  stacked: lRect.bottom <= vRect.top + 1,
                  sideBySide: lRect.right <= vRect.left + 1,
                  overflowsListItem:
                    lRect.right > liRect.right + 1 || vRect.right > liRect.right + 1,
                };
              })
              .filter((row): row is NonNullable<typeof row> => row !== null);

            return {
              docOverflow,
              cardOverflow,
              stepCountActual: labels.length,
              expectedStepCount: stepCount,
              stepBoxes,
              stepOverlaps,
              summaryRows,
              narrow,
            };
          },
          { stepCount: expectedSteps, narrow: viewportWidth < 600 }
        );

        expect(layoutReport.docOverflow, JSON.stringify(layoutReport)).toBe(false);
        expect(layoutReport.cardOverflow, JSON.stringify(layoutReport)).toBe(false);
        expect(layoutReport.stepCountActual).toBe(expectedSteps);
        expect(layoutReport.stepOverlaps).toEqual([]);
        for (const step of layoutReport.stepBoxes) {
          expect(step.rect.width, JSON.stringify(step)).toBeGreaterThan(0);
          expect(step.rect.height, JSON.stringify(step)).toBeGreaterThan(0);
          expect(step.clippedByCard, JSON.stringify(step)).toBe(false);
          expect(step.overflowsStep, JSON.stringify(step)).toBe(false);
          expect(step.scrollWidth, JSON.stringify(step)).toBeLessThanOrEqual(step.clientWidth + 1);
        }
        expect(layoutReport.summaryRows.length).toBeGreaterThan(0);
        for (const row of layoutReport.summaryRows) {
          expect(row.overlaps, JSON.stringify(row)).toBe(false);
          expect(row.overflowsListItem, JSON.stringify(row)).toBe(false);
          if (isNarrow) {
            expect(row.stacked, JSON.stringify(row)).toBe(true);
          } else {
            expect(row.sideBySide, JSON.stringify(row)).toBe(true);
          }
        }
      };

      const walkOfferWizardToReview = async (locale: "et" | "en") => {
        const nextLabel = locale === "et" ? "Järgmine" : "Next";
        const tomorrowLabel = locale === "et" ? "Homme hommikul" : "Tomorrow morning";

        await page.goto("/transportoffers/create");
        await page.locator("#city").fill("Tallinn");
        await page.locator("#address").fill("Viru väljak 1");
        await page.getByRole("button", { name: nextLabel }).click();

        await page.locator("#city").fill("Tartu");
        await page.locator("#address").fill("Raekoja plats 1");
        await page.getByRole("button", { name: nextLabel }).click();

        await page.locator("#car-number").fill("123ABC");
        await page.getByRole("button", { name: nextLabel }).click();

        await page.locator("#seat-count").fill("3");
        await page.getByRole("button", { name: tomorrowLabel }).click();
        await page.getByRole("button", { name: nextLabel }).click();

        const instantBookLabel = locale === "et" ? "Kiirbroneerimine:" : "Instant Booking:";
        await expect(page.getByText(instantBookLabel)).toBeVisible();
      };

      const walkNeedWizardToReview = async (locale: "et" | "en") => {
        const nextLabel = locale === "et" ? "Järgmine" : "Next";
        const tomorrowLabel = locale === "et" ? "Homme hommikul" : "Tomorrow morning";

        await page.goto("/transportneeds/create");
        await page.locator("#city").fill("Tallinn");
        await page.locator("#address").fill("Viru väljak 1");
        await page.getByRole("button", { name: nextLabel }).click();

        await page.locator("#city").fill("Tartu");
        await page.locator("#address").fill("Raekoja plats 1");
        await page.getByRole("button", { name: nextLabel }).click();

        await page.locator("#person-count").fill("2");
        await page.getByRole("button", { name: tomorrowLabel }).click();
        await page.getByRole("button", { name: nextLabel }).click();

        const passengersLabel = locale === "et" ? "Inimeste arv" : "Passengers";
        await expect(page.getByText(passengersLabel)).toBeVisible();
      };

      await page.setViewportSize({ width: viewportWidth, height: 844 });
      const isNarrow = viewportWidth < 600;

      // Estonian locale
      await walkOfferWizardToReview("et");
      await assertStepperAndSummaryLayout(5, isNarrow);
      await walkNeedWizardToReview("et");
      await assertStepperAndSummaryLayout(4, isNarrow);

      // Switch to English locale and verify both wizards again
      await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
      await walkOfferWizardToReview("en");
      await assertStepperAndSummaryLayout(5, isNarrow);
      await walkNeedWizardToReview("en");
      await assertStepperAndSummaryLayout(4, isNarrow);

      expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
      expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
    });
  }
});
