import { alpha, createTheme, Theme } from "@mui/material/styles";
import type { PaletteMode } from "@mui/material";

export function createAppTheme(mode: PaletteMode): Theme {
  const isDark = mode === "dark";

  const primaryMain = isDark ? "#2DD4BF" : "#0F766E";
  const primaryDark = isDark ? "#14B8A6" : "#115E59";
  const primaryContrast = isDark ? "#042F2E" : "#FFFFFF";

  const infoMain = isDark ? "#60A5FA" : "#1D4ED8";
  const infoDark = isDark ? "#3B82F6" : "#1E3A8A";
  const infoContrast = isDark ? "#0B1120" : "#FFFFFF";

  const bgDefault = isDark ? "#0B1120" : "#F6F8FA";
  const bgPaper = isDark ? "#111827" : "#FFFFFF";
  const textPrimary = isDark ? "#F8FAFC" : "#0F172A";
  const textSecondary = isDark ? "#94A3B8" : "#475569";
  const dividerColor = isDark ? "rgba(148, 163, 184, 0.16)" : "rgba(15, 23, 42, 0.09)";

  return createTheme({
    palette: {
      mode,
      primary: {
        main: primaryMain,
        dark: primaryDark,
        contrastText: primaryContrast,
      },
      secondary: {
        main: infoMain,
        dark: infoDark,
        contrastText: infoContrast,
      },
      info: {
        main: infoMain,
        dark: infoDark,
        contrastText: infoContrast,
      },
      background: {
        default: bgDefault,
        paper: bgPaper,
      },
      text: {
        primary: textPrimary,
        secondary: textSecondary,
      },
      divider: dividerColor,
    },
    shape: {
      borderRadius: 12,
    },
    typography: {
      fontFamily:
        '"Plus Jakarta Sans", "Inter", -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif',
      h1: { fontWeight: 800, letterSpacing: "-0.025em" },
      h2: { fontWeight: 800, letterSpacing: "-0.025em" },
      h3: { fontWeight: 700, letterSpacing: "-0.02em" },
      h4: { fontWeight: 700, letterSpacing: "-0.015em" },
      h5: { fontWeight: 700, letterSpacing: "-0.01em" },
      h6: { fontWeight: 600 },
      button: {
        textTransform: "none",
        fontWeight: 600,
      },
    },
    components: {
      MuiCssBaseline: {
        styleOverrides: {
          body: {
            backgroundColor: bgDefault,
            color: textPrimary,
            transition: "background-color 180ms ease, color 180ms ease",
          },
          "a:focus-visible, button:focus-visible, input:focus-visible, textarea:focus-visible, select:focus-visible":
            {
              outline: `2px solid ${primaryMain}`,
              outlineOffset: "2px",
            },
        },
      },
      MuiAppBar: {
        styleOverrides: {
          root: {
            backgroundImage: "none",
            backgroundColor: alpha(bgPaper, isDark ? 0.88 : 0.92),
            backdropFilter: "blur(12px)",
            color: textPrimary,
            borderBottom: `1px solid ${dividerColor}`,
            boxShadow: "none",
          },
        },
      },
      MuiCard: {
        styleOverrides: {
          root: {
            backgroundImage: "none",
            borderRadius: 16,
            border: `1px solid ${dividerColor}`,
            boxShadow: isDark
              ? "0 4px 20px rgba(0, 0, 0, 0.35)"
              : "0 2px 12px rgba(15, 23, 42, 0.05)",
            transition: "box-shadow 180ms ease, border-color 180ms ease, transform 180ms ease",
          },
        },
      },
      MuiPaper: {
        styleOverrides: {
          root: {
            backgroundImage: "none",
          },
        },
      },
      MuiButton: {
        styleOverrides: {
          root: {
            borderRadius: 10,
            fontWeight: 600,
            boxShadow: "none",
            "&:hover": {
              boxShadow: "none",
            },
          },
        },
      },
      MuiChip: {
        styleOverrides: {
          root: {
            fontWeight: 600,
            borderRadius: 8,
          },
        },
      },
      MuiDialog: {
        styleOverrides: {
          paper: {
            borderRadius: 16,
            border: `1px solid ${dividerColor}`,
          },
        },
      },
      MuiAccordion: {
        styleOverrides: {
          root: {
            border: `1px solid ${dividerColor}`,
            borderRadius: "12px !important",
            marginBottom: "10px",
            boxShadow: "none",
            "&:before": {
              display: "none",
            },
          },
        },
      },
      MuiTableHead: {
        styleOverrides: {
          root: {
            backgroundColor: isDark ? alpha("#1E293B", 0.7) : alpha("#0F172A", 0.03),
          },
        },
      },
    },
  });
}
