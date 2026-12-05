import React, { createContext, useCallback, useContext, useEffect, useMemo, useState } from "react";
import { CssBaseline, PaletteMode } from "@mui/material";
import { ThemeProvider } from "@mui/material/styles";
import { createAppTheme } from "../theme/createAppTheme";

export const THEME_STORAGE_KEY = "rideshare.theme";

export interface ThemeContextValue {
  mode: PaletteMode;
  setMode: (next: PaletteMode) => void;
  toggleColorMode: () => void;
}

export function loadStoredThemeMode(): PaletteMode | null {
  try {
    if (typeof window !== "undefined" && window.localStorage) {
      const stored = window.localStorage.getItem(THEME_STORAGE_KEY);
      if (stored === "light" || stored === "dark") {
        return stored;
      }
    }
  } catch {
    // Ignore storage access errors in restricted environments
  }
  return null;
}

export function getSystemThemeMode(): PaletteMode {
  try {
    if (typeof window !== "undefined" && typeof window.matchMedia === "function") {
      return window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
    }
  } catch {
    // Ignore matchMedia errors
  }
  return "light";
}

export function getInitialThemeMode(): PaletteMode {
  return loadStoredThemeMode() ?? getSystemThemeMode();
}

export function saveStoredThemeMode(mode: PaletteMode): void {
  try {
    if (typeof window !== "undefined" && window.localStorage) {
      window.localStorage.setItem(THEME_STORAGE_KEY, mode);
    }
  } catch {
    // Ignore storage access errors in restricted environments
  }
}

const ThemeModeContext = createContext<ThemeContextValue>({
  mode: "light",
  setMode: () => undefined,
  toggleColorMode: () => undefined,
});

export const useThemeMode = () => useContext(ThemeModeContext);

export const AppThemeProvider = ({ children }: { children: React.ReactNode }) => {
  const [mode, setModeState] = useState<PaletteMode>(() => getInitialThemeMode());

  const setMode = useCallback((next: PaletteMode) => {
    setModeState(next);
    saveStoredThemeMode(next);
  }, []);

  const toggleColorMode = useCallback(() => {
    const next: PaletteMode = mode === "dark" ? "light" : "dark";
    setModeState(next);
    saveStoredThemeMode(next);
  }, [mode]);

  useEffect(() => {
    if (typeof document !== "undefined") {
      document.documentElement.dataset.theme = mode;
      document.documentElement.style.colorScheme = mode;
    }
  }, [mode]);

  const theme = useMemo(() => createAppTheme(mode), [mode]);
  const value = useMemo(
    () => ({ mode, setMode, toggleColorMode }),
    [mode, setMode, toggleColorMode]
  );

  return (
    <ThemeModeContext.Provider value={value}>
      <ThemeProvider theme={theme}>
        <CssBaseline />
        {children}
      </ThemeProvider>
    </ThemeModeContext.Provider>
  );
};
