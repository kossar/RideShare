import { expect, type Locator, type Page } from "@playwright/test";

const TRANSPARENT_PNG_BASE64 =
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=";

export function createMockJwt(payload: Record<string, unknown>): string {
  const encode = (obj: Record<string, unknown>) =>
    Buffer.from(JSON.stringify(obj)).toString("base64url");
  return `${encode({ alg: "HS256", typ: "JWT" })}.${encode(payload)}.mock-sig`;
}

export async function mockExternalAssets(page: Page): Promise<void> {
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

  await page.route("**/hubs/rides/**", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        connectionId: "mock-connection",
        negotiateVersion: 1,
        availableTransports: [],
      }),
    });
  });
}

export function attachErrorTrackers(page: Page): {
  pageErrors: string[];
  consoleErrors: string[];
} {
  const pageErrors: string[] = [];
  const consoleErrors: string[] = [];
  page.on("pageerror", (err) => pageErrors.push(err.message));
  page.on("console", (msg) => {
    if (msg.type() === "error") {
      consoleErrors.push(msg.text());
    }
  });
  return { pageErrors, consoleErrors };
}

export async function expectNoHorizontalOverflow(page: Page, contextLabel?: string): Promise<void> {
  const metrics = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    clientWidth: document.documentElement.clientWidth,
    innerWidth: window.innerWidth,
  }));
  const prefix = contextLabel ? `${contextLabel}: ` : "";
  expect(
    metrics.scrollWidth,
    `${prefix}unexpected horizontal overflow (${JSON.stringify(metrics)})`
  ).toBeLessThanOrEqual(metrics.clientWidth);
}

export async function expectFitsViewportWidth(
  locator: Locator,
  page: Page,
  contextLabel?: string
): Promise<void> {
  await expect(locator, contextLabel).toBeVisible();
  const box = await locator.boundingBox();
  const viewportWidth = page.viewportSize()?.width ?? 0;
  const prefix = contextLabel ? `${contextLabel}: ` : "";
  expect(box, `${prefix}missing bounding box`).not.toBeNull();
  expect(box!.width, `${prefix}element has zero width`).toBeGreaterThan(0);
  expect(box!.x, `${prefix}element clipped on left`).toBeGreaterThanOrEqual(0);
  if (viewportWidth > 0) {
    expect(
      box!.x + box!.width,
      `${prefix}element exceeds viewport width ${viewportWidth} (right=${box!.x + box!.width})`
    ).toBeLessThanOrEqual(viewportWidth + 1);
  }
}
