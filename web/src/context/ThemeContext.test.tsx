import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  AppThemeProvider,
  getInitialThemeMode,
  THEME_STORAGE_KEY,
  useThemeMode,
} from "./ThemeContext";

const ThemeProbe = () => {
  const { mode, toggleColorMode } = useThemeMode();
  return (
    <div>
      <span data-testid="theme-mode">{mode}</span>
      <button type="button" onClick={toggleColorMode}>
        Toggle theme
      </button>
    </div>
  );
};

describe("ThemeContext Light/Dark mode", () => {
  afterEach(() => {
    cleanup();
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    delete document.documentElement.dataset.theme;
    document.documentElement.style.colorScheme = "";
    vi.restoreAllMocks();
  });

  it("defaults to system prefers-color-scheme when no stored preference exists", () => {
    const originalMatchMedia = window.matchMedia;
    Object.defineProperty(window, "matchMedia", {
      writable: true,
      configurable: true,
      value: vi.fn().mockImplementation(
        (query: string) =>
          ({
            matches: query === "(prefers-color-scheme: dark)",
            media: query,
            onchange: null,
            addListener: vi.fn(),
            removeListener: vi.fn(),
            addEventListener: vi.fn(),
            removeEventListener: vi.fn(),
            dispatchEvent: vi.fn(),
          }) as unknown as MediaQueryList
      ),
    });

    try {
      expect(getInitialThemeMode()).toBe("dark");
    } finally {
      Object.defineProperty(window, "matchMedia", {
        writable: true,
        configurable: true,
        value: originalMatchMedia,
      });
    }
  });

  it("toggles between light and dark modes, persists to localStorage, and updates document theme", () => {
    window.localStorage.setItem(THEME_STORAGE_KEY, "light");

    render(
      <AppThemeProvider>
        <ThemeProbe />
      </AppThemeProvider>
    );

    expect(screen.getByTestId("theme-mode")).toHaveTextContent("light");
    expect(document.documentElement.dataset.theme).toBe("light");

    fireEvent.click(screen.getByRole("button", { name: "Toggle theme" }));

    expect(screen.getByTestId("theme-mode")).toHaveTextContent("dark");
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe("dark");
    expect(document.documentElement.dataset.theme).toBe("dark");
    expect(document.documentElement.style.colorScheme).toBe("dark");

    fireEvent.click(screen.getByRole("button", { name: "Toggle theme" }));

    expect(screen.getByTestId("theme-mode")).toHaveTextContent("light");
    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe("light");
    expect(document.documentElement.dataset.theme).toBe("light");
  });
});
