import { expect, Page, test } from "@playwright/test";
import { attachErrorTrackers } from "../e2e/helpers";

const MAILPIT_URL = process.env.E2E_MAILPIT_URL ?? "http://127.0.0.1:18025";
const TRANSPARENT_PNG_BASE64 =
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

/**
 * Only stub third-party CDN assets (Google Fonts / OSM tiles) so offline or slow external
 * CDNs never cause flakes. All /api/** and /hubs/** traffic hits the real API + PostgreSQL.
 */
async function stubThirdPartyAssetsOnly(page: Page): Promise<void> {
  await page.route("https://fonts.{googleapis,gstatic}.com/**", async (route) => {
    await route.fulfill({ status: 200, contentType: "text/css", body: "" });
  });
  await page.route("https://*.tile.openstreetmap.org/**", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "image/png",
      body: Buffer.from(TRANSPARENT_PNG_BASE64, "base64"),
    });
  });
}

interface MailpitMessageSummary {
  ID: string;
  To: Array<{ Address: string }>;
  Subject: string;
}

async function waitForConfirmationLink(
  recipientEmail: string,
  timeoutMs = 20_000
): Promise<string> {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    const listResp = await fetch(`${MAILPIT_URL}/api/v1/messages`);
    if (listResp.ok) {
      const data = (await listResp.json()) as { messages?: MailpitMessageSummary[] };
      const match = data.messages?.find((m) =>
        m.To?.some((to) => to.Address.toLowerCase() === recipientEmail.toLowerCase())
      );
      if (match) {
        const detailResp = await fetch(`${MAILPIT_URL}/api/v1/message/${match.ID}`);
        if (detailResp.ok) {
          const detail = (await detailResp.json()) as { Text?: string; HTML?: string };
          const body = detail.Text ?? detail.HTML ?? "";
          const urlMatch = body.match(/https?:\/\/[^\s"'<>]+\/identity\/confirm-email[^\s"'<>]*/i);
          if (urlMatch) {
            return urlMatch[0];
          }
        }
      }
    }
    await new Promise((r) => setTimeout(r, 300));
  }
  throw new Error(`Timed out waiting for confirmation email to ${recipientEmail} in Mailpit.`);
}

async function registerAndVerifyUser(
  page: Page,
  user: { firstName: string; lastName: string; phone: string; email: string; password: string }
): Promise<void> {
  await page.goto("/identity/register");
  await page.locator("#register-firstName").fill(user.firstName);
  await page.locator("#register-LastName").fill(user.lastName);
  await page.locator("#phone-number").fill(user.phone);
  await page.locator("#register-email").fill(user.email);
  await page.locator("#register-password").fill(user.password);
  await page.locator("#register-password-confirmation").fill(user.password);
  await page.getByRole("button", { name: "Registreeru" }).click();

  await expect(page).toHaveURL(/\/$/, { timeout: 15_000 });
  await expect(page.getByRole("button", { name: "Kasutaja menüü" })).toContainText(user.firstName);

  // Confirm email via real SMTP -> Mailpit -> /identity/confirm-email -> PostgreSQL
  const confirmUrl = await waitForConfirmationLink(user.email);
  await page.goto(confirmUrl);
  await expect(page.getByRole("heading", { name: "Kinnita e-mail" })).toBeVisible();
  await expect(page.getByText(/e-maili aadress on kinnitatud/i)).toBeVisible({ timeout: 15_000 });
}

test.describe("RideShare full-stack E2E (Real API + PostgreSQL 16 + Mailpit + SignalR)", () => {
  test("health endpoint and seeded FAQ load directly from real PostgreSQL", async ({
    page,
    request,
  }) => {
    const { pageErrors, consoleErrors } = attachErrorTrackers(page);
    await stubThirdPartyAssetsOnly(page);

    const healthResp = await request.get("/health");
    expect(healthResp.status()).toBe(200);

    await page.goto("/faq");
    await expect(page.getByRole("heading", { name: /Korduma kippuvad küsimused/i })).toBeVisible();
    // Seeded FAQ accordion items must render from PostgreSQL
    await expect(page.locator(".MuiAccordion-root").first()).toBeVisible({ timeout: 15_000 });

    expect(pageErrors, `Uncaught page errors: ${pageErrors.join("\n")}`).toEqual([]);
    expect(consoleErrors, `Console errors: ${consoleErrors.join("\n")}`).toEqual([]);
  });

  test("register, verify email via SMTP, post ride need, match as driver, accept, and exchange live SignalR chat", async ({
    browser,
  }) => {
    const runId = Date.now();
    const passenger = {
      firstName: "Kati",
      lastName: "Kask",
      phone: "+372 5551 0001",
      email: `passenger.${runId}@rideshare.test`,
      password: "E2ePassword1!",
    };
    const driver = {
      firstName: "Mati",
      lastName: "Mets",
      phone: "+372 5551 0002",
      email: `driver.${runId}@rideshare.test`,
      password: "E2ePassword1!",
    };

    const passengerContext = await browser.newContext();
    const driverContext = await browser.newContext();
    const passengerPage = await passengerContext.newPage();
    const driverPage = await driverContext.newPage();

    const passengerErrors = attachErrorTrackers(passengerPage);
    const driverErrors = attachErrorTrackers(driverPage);

    await stubThirdPartyAssetsOnly(passengerPage);
    await stubThirdPartyAssetsOnly(driverPage);

    try {
      // 1. Register & email-verify both users against real PostgreSQL + Mailpit SMTP
      await registerAndVerifyUser(passengerPage, passenger);
      await registerAndVerifyUser(driverPage, driver);

      // Verify auth session survives full page reload
      await passengerPage.reload();
      await expect(passengerPage.getByRole("button", { name: "Kasutaja menüü" })).toContainText(
        passenger.firstName
      );

      // 2. Passenger creates a real ride need (Tallinn -> Tartu) persisted in PostgreSQL
      await passengerPage.goto("/transportneeds/create");
      await passengerPage.locator("#city").fill("Tallinn");
      await passengerPage.locator("#address").fill("Viru väljak 4");
      await passengerPage.getByRole("button", { name: "Järgmine" }).click();

      await passengerPage.locator("#city").fill("Tartu");
      await passengerPage.locator("#address").fill("Raekoja plats 1");
      await passengerPage.getByRole("button", { name: "Järgmine" }).click();

      await passengerPage.locator("#person-count").fill("1");
      await passengerPage.locator("#price").fill("15");
      await passengerPage.locator("#comment").fill(`E2E fullstack ride ${runId}`);

      const futureDate = new Date(Date.now() + 7 * 24 * 60 * 60 * 1000);
      const dd = String(futureDate.getDate()).padStart(2, "0");
      const mm = String(futureDate.getMonth() + 1).padStart(2, "0");
      const yyyy = String(futureDate.getFullYear());
      const dateInput = passengerPage.getByLabel(/Algusaeg/i);
      await dateInput.click();
      await dateInput.pressSequentially(`${dd}${mm}${yyyy}1030`);
      await passengerPage.getByRole("button", { name: "Järgmine" }).click();

      await expect(passengerPage.getByText(/Tallinn/)).toBeVisible();
      await expect(passengerPage.getByText(/Tartu/)).toBeVisible();
      await passengerPage.getByRole("button", { name: "Lõpeta ja salvesta" }).click();

      await expect(passengerPage).toHaveURL(/\/transportneeds$/, { timeout: 15_000 });

      // Reload to prove persistence in PostgreSQL
      await passengerPage.reload();
      await expect(passengerPage.getByText("Tallinn").first()).toBeVisible({ timeout: 15_000 });
      await expect(passengerPage.getByText("Tartu").first()).toBeVisible();

      // 3. Driver browses /transportneeds, opens the ride need, and submits an offer
      await driverPage.goto("/transportneeds");
      await expect(driverPage.getByText("Tallinn").first()).toBeVisible({ timeout: 15_000 });
      await driverPage.getByRole("link", { name: "Vaata" }).first().click();
      await expect(driverPage.getByText(`E2E fullstack ride ${runId}`)).toBeVisible({
        timeout: 15_000,
      });

      const needDetailUrl = driverPage.url();

      // Contact PII must be hidden before acceptance
      await expect(driverPage.getByText(passenger.phone)).toHaveCount(0);

      await driverPage.getByRole("button", { name: "Tee pakkumine" }).click();
      await driverPage.getByLabel(/Sõiduki mark/i).fill("Skoda");
      await driverPage.getByLabel(/Sõiduki mudel/i).fill("Octavia");
      await driverPage.getByLabel(/Registrinumber/i).fill("123E2E");
      await driverPage.getByRole("button", { name: "Saada pakkumine" }).click();

      await expect(driverPage.getByText("Pakkumine on esitatud.")).toBeVisible({ timeout: 15_000 });

      // 4. Passenger opens their ride need and accepts the driver's offer
      await passengerPage.goto(needDetailUrl);
      await expect(passengerPage.getByText("Mati Mets")).toBeVisible({ timeout: 15_000 });
      await passengerPage.getByRole("button", { name: "Kinnita" }).click();
      await expect(passengerPage.getByText("Kinnitatud", { exact: true })).toBeVisible({
        timeout: 15_000,
      });

      // 5. Driver reloads and sees accepted status + unlocked passenger PII
      await driverPage.reload();
      await expect(driverPage.getByText("Kinnitatud", { exact: true })).toBeVisible({
        timeout: 15_000,
      });
      await expect(driverPage.getByText(passenger.phone)).toBeVisible({ timeout: 15_000 });

      // 6. Both open Ride Chat and verify real-time SignalR message delivery + DB persistence
      await passengerPage
        .getByRole("button", { name: /Vestlus/i })
        .first()
        .click();
      await driverPage
        .getByRole("button", { name: /Vestlus/i })
        .first()
        .click();

      const chatMessage = `Kohtume Viru ees (${runId})`;
      await driverPage.getByPlaceholder(/Kirjuta sõnum/i).fill(chatMessage);
      await driverPage.getByRole("button", { name: /Saada/i }).click();

      // Passenger receives the message in real time via SignalR WebSocket (no reload)
      await expect(passengerPage.getByText(chatMessage)).toBeVisible({ timeout: 15_000 });

      // Reload passenger page and re-open chat to confirm PostgreSQL persistence
      await passengerPage.reload();
      await passengerPage
        .getByRole("button", { name: /Vestlus/i })
        .first()
        .click();
      await expect(passengerPage.getByText(chatMessage)).toBeVisible({ timeout: 15_000 });

      expect(
        passengerErrors.pageErrors,
        `Passenger page errors: ${passengerErrors.pageErrors.join("\n")}`
      ).toEqual([]);
      expect(
        driverErrors.pageErrors,
        `Driver page errors: ${driverErrors.pageErrors.join("\n")}`
      ).toEqual([]);
      expect(
        passengerErrors.consoleErrors,
        `Passenger console errors: ${passengerErrors.consoleErrors.join("\n")}`
      ).toEqual([]);
      expect(
        driverErrors.consoleErrors,
        `Driver console errors: ${driverErrors.consoleErrors.join("\n")}`
      ).toEqual([]);
    } finally {
      await passengerContext.close();
      await driverContext.close();
    }
  });
});
