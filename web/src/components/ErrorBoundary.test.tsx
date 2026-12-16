import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Link, MemoryRouter, Route, Routes } from "react-router-dom";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import App from "../App";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../context/ThemeContext";
import { LANGUAGE_STORAGE_KEY, setAppLanguage } from "../i18n";
import { BaseService } from "../services/BaseService";
import ErrorBoundary, { isChunkLoadError } from "./ErrorBoundary";

vi.mock("../containers/faq/FaqIndex", () => ({
  default: () => {
    throw new Error("Simulated route crash with INTERNAL_DB_TOKEN");
  },
}));

function ThrowingComponent({ error }: { error: Error }): JSX.Element {
  throw error;
}

describe("ErrorBoundary", () => {
  beforeEach(async () => {
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    await setAppLanguage("et");
  });

  afterEach(async () => {
    vi.restoreAllMocks();
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    await setAppLanguage("et");
  });

  describe("isChunkLoadError", () => {
    it("detects Vite, browser, and Webpack chunk-load errors", () => {
      const chunkError = new Error("Loading chunk 42 failed");
      chunkError.name = "ChunkLoadError";
      expect(isChunkLoadError(chunkError)).toBe(true);

      expect(
        isChunkLoadError(
          new TypeError("Failed to fetch dynamically imported module: https://app.test/assets/a.js")
        )
      ).toBe(true);
      expect(isChunkLoadError(new TypeError("Importing a module script failed."))).toBe(true);
      expect(isChunkLoadError(new TypeError("error loading dynamically imported module"))).toBe(
        true
      );
      expect(isChunkLoadError(new Error("Unable to preload CSS for /assets/app.css"))).toBe(true);
    });

    it("returns false for regular runtime errors and non-errors", () => {
      expect(isChunkLoadError(new Error("Cannot read properties of undefined"))).toBe(false);
      expect(isChunkLoadError(null)).toBe(false);
      expect(isChunkLoadError("boom")).toBe(false);
    });
  });

  it("renders children when no error occurs", () => {
    render(
      <ErrorBoundary>
        <div>Healthy route content</div>
      </ErrorBoundary>
    );

    expect(screen.getByText("Healthy route content")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("renders localized ET and EN fallback UI without leaking sensitive stack traces", async () => {
    const err = new Error("SENSITIVE_SECRET_XYZ");
    err.stack =
      "Error: SENSITIVE_SECRET_XYZ\n    at SecretInternalHandler (/srv/app/secret.ts:42:9)";

    render(
      <ErrorBoundary>
        <ThrowingComponent error={err} />
      </ErrorBoundary>
    );

    const alert = screen.getByRole("alert");
    expect(alert).toHaveTextContent("Midagi läks valesti");
    expect(screen.getByRole("button", { name: "Laadi uuesti" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Tagasi avalehele" })).toBeInTheDocument();

    expect(screen.queryByText(/SENSITIVE_SECRET_XYZ/)).not.toBeInTheDocument();
    expect(screen.queryByText(/SecretInternalHandler/)).not.toBeInTheDocument();

    await setAppLanguage("en");
    expect(await screen.findByText("Something went wrong")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Back to home" })).toBeInTheDocument();
  });

  it("renders stale-chunk recovery UI and calls onReload on Reload click", async () => {
    const user = userEvent.setup();
    const onReload = vi.fn();

    render(
      <ErrorBoundary onReload={onReload}>
        <ThrowingComponent
          error={new TypeError("Failed to fetch dynamically imported module: /assets/Faq-123.js")}
        />
      </ErrorBoundary>
    );

    expect(screen.getByRole("alert")).toHaveTextContent("Rakendusest on saadaval uus versioon");
    await user.click(screen.getByRole("button", { name: "Laadi uuesti" }));
    expect(onReload).toHaveBeenCalledTimes(1);

    await setAppLanguage("en");
    expect(await screen.findByText("A new version of the app is available")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Reload" }));
    expect(onReload).toHaveBeenCalledTimes(2);
  });

  it("recovers and navigates back to home when Back to home is clicked", async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter initialEntries={["/broken"]}>
        <ErrorBoundary>
          <Routes>
            <Route path="/" element={<div>Home page recovered</div>} />
            <Route
              path="/broken"
              element={<ThrowingComponent error={new Error("Unexpected render crash")} />}
            />
          </Routes>
        </ErrorBoundary>
      </MemoryRouter>
    );

    expect(screen.getByRole("alert")).toHaveTextContent("Midagi läks valesti");
    await user.click(screen.getByRole("button", { name: "Tagasi avalehele" }));
    expect(await screen.findByText("Home page recovered")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("resets error state automatically when navigating to another route", async () => {
    const user = userEvent.setup();

    render(
      <MemoryRouter initialEntries={["/broken"]}>
        <nav>
          <Link to="/healthy">Go healthy</Link>
        </nav>
        <ErrorBoundary>
          <Routes>
            <Route path="/healthy" element={<div>Healthy destination</div>} />
            <Route
              path="/broken"
              element={<ThrowingComponent error={new Error("Broken view")} />}
            />
          </Routes>
        </ErrorBoundary>
      </MemoryRouter>
    );

    expect(screen.getByRole("alert")).toBeInTheDocument();
    await user.click(screen.getByRole("link", { name: "Go healthy" }));
    expect(await screen.findByText("Healthy destination")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it.each(["light", "dark"] as const)("renders fallback cleanly in %s mode", (themeMode) => {
    window.localStorage.setItem(THEME_STORAGE_KEY, themeMode);

    render(
      <AppThemeProvider>
        <ErrorBoundary>
          <ThrowingComponent error={new Error("Theme mode test crash")} />
        </ErrorBoundary>
      </AppThemeProvider>
    );

    expect(document.documentElement.dataset.theme).toBe(themeMode);
    expect(screen.getByRole("alert")).toHaveTextContent("Midagi läks valesti");
  });

  it("catches route crashes inside App.tsx and keeps navigation and footer intact", async () => {
    const user = userEvent.setup();
    vi.spyOn(BaseService, "getAll").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: [],
    });

    render(
      <MemoryRouter initialEntries={["/faq"]}>
        <App />
      </MemoryRouter>
    );

    expect(await screen.findByRole("alert", undefined, { timeout: 5000 })).toHaveTextContent(
      "Midagi läks valesti"
    );
    expect(screen.getByRole("banner")).toBeInTheDocument();
    expect(screen.getByRole("contentinfo")).toBeInTheDocument();
    expect(screen.queryByText(/INTERNAL_DB_TOKEN/)).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Tagasi avalehele" }));
    await waitFor(() => {
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });
    expect(
      await screen.findByRole("heading", { name: "Tahan Küüti" }, { timeout: 5000 })
    ).toBeInTheDocument();
  });
});
