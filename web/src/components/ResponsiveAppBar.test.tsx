import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, describe, expect, it, vi } from "vitest";
import Login from "../containers/identity/Login";
import { AppContextProvider } from "../context/AppContext";
import { AppThemeProvider, THEME_STORAGE_KEY } from "../context/ThemeContext";
import { LANGUAGE_STORAGE_KEY, setAppLanguage } from "../i18n";
import ResponsiveAppBar from "./ResponsiveAppBar";

function renderAppBar() {
  return render(
    <MemoryRouter>
      <AppContextProvider
        value={{
          auth: { firstname: "", lastname: "", token: null },
          setState: vi.fn(),
        }}
      >
        <AppThemeProvider>
          <ResponsiveAppBar />
        </AppThemeProvider>
      </AppContextProvider>
    </MemoryRouter>
  );
}

describe("ResponsiveAppBar language switcher", () => {
  afterEach(async () => {
    cleanup();
    window.localStorage.removeItem(LANGUAGE_STORAGE_KEY);
    window.localStorage.removeItem(THEME_STORAGE_KEY);
    await setAppLanguage("et");
  });

  it("switches UI copy between ET and EN without page reload and persists preference", async () => {
    await setAppLanguage("et");
    renderAppBar();

    expect(screen.getAllByText("Avaleht").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Soovid").length).toBeGreaterThan(0);
    expect(screen.getAllByText("KKK").length).toBeGreaterThan(0);

    const enButton = screen.getByRole("button", { name: "Lülitu inglise keelele" });
    const etButton = screen.getByRole("button", { name: "Lülitu eesti keelele" });
    expect(etButton).toHaveAttribute("aria-pressed", "true");
    expect(enButton).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(enButton);

    await waitFor(() => {
      expect(screen.getAllByText("Home").length).toBeGreaterThan(0);
      expect(screen.getAllByText("Ride requests").length).toBeGreaterThan(0);
      expect(screen.getAllByText("FAQ").length).toBeGreaterThan(0);
    });

    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("en");
    expect(enButton).toHaveAttribute("aria-pressed", "true");
    expect(etButton).toHaveAttribute("aria-pressed", "false");

    fireEvent.click(etButton);

    await waitFor(() => {
      expect(screen.getAllByText("Avaleht").length).toBeGreaterThan(0);
    });
    expect(window.localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe("et");
  });

  it("updates active form validation errors live when switching languages", async () => {
    await setAppLanguage("et");
    render(
      <MemoryRouter>
        <AppContextProvider
          value={{
            auth: { firstname: "", lastname: "", token: null },
            setState: vi.fn(),
          }}
        >
          <ResponsiveAppBar />
          <Login />
        </AppContextProvider>
      </MemoryRouter>
    );

    const submitBtn = screen.getByRole("button", { name: "Logi sisse" });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(screen.getByText("E-mail on kohustuslik")).toBeInTheDocument();
      expect(screen.getByText("Parool on kohustuslik")).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole("button", { name: "Lülitu inglise keelele" }));

    await waitFor(() => {
      expect(screen.getByText("Email is required")).toBeInTheDocument();
      expect(screen.getByText("Password is required")).toBeInTheDocument();
    });
  });

  it("toggles Light and Dark theme from the header button", async () => {
    window.localStorage.setItem(THEME_STORAGE_KEY, "light");
    await setAppLanguage("et");
    renderAppBar();

    const darkToggle = screen.getByRole("button", { name: "Lülitu tumedale režiimile" });
    fireEvent.click(darkToggle);

    expect(window.localStorage.getItem(THEME_STORAGE_KEY)).toBe("dark");
    expect(screen.getByRole("button", { name: "Lülitu heledale režiimile" })).toBeInTheDocument();
  });
});
