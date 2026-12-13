import { expect, Page, test } from "@playwright/test";
import { attachErrorTrackers, createMockJwt, mockExternalAssets } from "./helpers";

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
  }) => {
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

    // Language switcher ET -> EN -> ET without reload
    await page.getByRole("button", { name: "Lülitu inglise keelele" }).click();
    await expect(page.getByRole("link", { name: "Ride requests" })).toBeVisible();
    await expect(page.getByRole("link", { name: "Ride offers" })).toBeVisible();
    await page.getByRole("button", { name: "Switch to Estonian" }).click();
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

    // Open mobile navigation drawer
    await page.getByRole("button", { name: "Ava navigeerimismenüü" }).click();
    await expect(page.getByRole("link", { name: "Avaleht" })).toBeVisible();
    await page.keyboard.press("Escape");

    // Switch mobile view from List to Map and back
    await page.getByRole("button", { name: "Kaart" }).click();
    await expect(page.getByRole("region", { name: "Sõitude kaart" })).toBeVisible();
    await page.getByRole("button", { name: "Nimekiri" }).click();
    await expect(page.locator("p", { hasText: "Tallinn" })).toBeVisible();

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("ErrorBoundary catches stale chunk failures in Light/Dark mode with ET/EN and recovers", async ({
    page,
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
    await page.getByRole("link", { name: "KKK" }).click();

    const alert = page.getByRole("alert");
    await expect(alert).toBeVisible();
    await expect(alert).toContainText("Rakendusest on saadaval uus versioon");
    await expect(page.getByRole("button", { name: "Laadi uuesti" })).toBeVisible();
    await expect(page.getByRole("button", { name: "Tagasi avalehele" })).toBeVisible();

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
    await expect(page.getByRole("heading", { name: "Vestlus: Kalle Kivi" })).toBeVisible();
    await expect(page.getByText("Kohtume Balti jaamas").first()).toBeVisible();

    // Mobile stacked view: back button returns to list
    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole("button", { name: "Kõik vestlused" }).click();
    await expect(page.getByText("Kalle Kivi").first()).toBeVisible();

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
});
