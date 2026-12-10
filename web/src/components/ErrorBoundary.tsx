import ErrorOutlineIcon from "@mui/icons-material/ErrorOutline";
import HomeIcon from "@mui/icons-material/Home";
import RefreshIcon from "@mui/icons-material/Refresh";
import SystemUpdateAltIcon from "@mui/icons-material/SystemUpdateAlt";
import { Box, Button, Container, Paper, Stack, Typography } from "@mui/material";
import { alpha } from "@mui/material/styles";
import React, { Component, ErrorInfo } from "react";
import { useTranslation } from "react-i18next";
import { useInRouterContext, useLocation, useNavigate } from "react-router-dom";

const CHUNK_ERROR_PATTERNS = [
  /failed to fetch dynamically imported module/i,
  /importing a module script failed/i,
  /error loading dynamically imported module/i,
  /loading chunk [\w-]+ failed/i,
  /unable to preload css/i,
];

/**
 * Determines whether a caught error represents a failed dynamic import or stale
 * route chunk after a deployment.
 */
export function isChunkLoadError(error: unknown): boolean {
  if (!error || typeof error !== "object") {
    return false;
  }
  const maybeError = error as { name?: unknown; message?: unknown };
  if (maybeError.name === "ChunkLoadError") {
    return true;
  }
  if (typeof maybeError.message === "string") {
    return CHUNK_ERROR_PATTERNS.some((pattern) => pattern.test(maybeError.message as string));
  }
  return false;
}

export interface ErrorBoundaryProps {
  children: React.ReactNode;
  onReset?: () => void;
  onReload?: () => void;
  onGoHome?: () => void;
}

interface ErrorBoundaryInnerProps extends ErrorBoundaryProps {
  resetKey?: string;
  navigateHome?: (isChunkError: boolean) => void;
}

interface ErrorBoundaryState {
  hasError: boolean;
  isChunkError: boolean;
}

interface ErrorFallbackProps {
  isChunkError: boolean;
  onReload: () => void;
  onGoHome: () => void;
}

const ErrorFallback = ({ isChunkError, onReload, onGoHome }: ErrorFallbackProps) => {
  const { t } = useTranslation();

  return (
    <Container maxWidth="sm" sx={{ my: { xs: 4, sm: 8 } }}>
      <Paper
        role="alert"
        variant="outlined"
        sx={{
          p: { xs: 3, sm: 4 },
          textAlign: "center",
          borderRadius: 3,
          bgcolor: "background.paper",
          borderColor: "divider",
        }}
      >
        <Box
          sx={{
            width: 56,
            height: 56,
            mx: "auto",
            mb: 2.5,
            borderRadius: "50%",
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            bgcolor: (theme) =>
              alpha(isChunkError ? theme.palette.warning.main : theme.palette.error.main, 0.12),
            color: isChunkError ? "warning.main" : "error.main",
          }}
        >
          {isChunkError ? (
            <SystemUpdateAltIcon fontSize="large" aria-hidden="true" />
          ) : (
            <ErrorOutlineIcon fontSize="large" aria-hidden="true" />
          )}
        </Box>

        <Typography variant="h5" component="h1" gutterBottom>
          {isChunkError ? t("errors.boundary.chunkTitle") : t("errors.boundary.title")}
        </Typography>

        <Typography variant="body1" color="text.secondary" sx={{ mb: 3 }}>
          {isChunkError ? t("errors.boundary.chunkDescription") : t("errors.boundary.description")}
        </Typography>

        <Stack
          direction={{ xs: "column", sm: "row" }}
          spacing={1.5}
          justifyContent="center"
          alignItems="stretch"
        >
          <Button variant="contained" startIcon={<RefreshIcon />} onClick={onReload}>
            {t("errors.boundary.reload")}
          </Button>
          <Button variant="outlined" startIcon={<HomeIcon />} onClick={onGoHome}>
            {t("errors.boundary.backToHome")}
          </Button>
        </Stack>
      </Paper>
    </Container>
  );
};

class ErrorBoundaryInner extends Component<ErrorBoundaryInnerProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = {
    hasError: false,
    isChunkError: false,
  };

  static getDerivedStateFromError(error: Error): ErrorBoundaryState {
    return {
      hasError: true,
      isChunkError: isChunkLoadError(error),
    };
  }

  componentDidCatch(_error: Error, _errorInfo: ErrorInfo): void {
    // Error details are intentionally suppressed from the UI in production.
  }

  componentDidUpdate(prevProps: ErrorBoundaryInnerProps): void {
    if (this.state.hasError && prevProps.resetKey !== this.props.resetKey) {
      this.setState({ hasError: false, isChunkError: false });
    }
  }

  private handleReset = (): void => {
    this.setState({ hasError: false, isChunkError: false });
    this.props.onReset?.();
  };

  private handleReload = (): void => {
    if (this.props.onReload) {
      this.props.onReload();
      return;
    }
    window.location.reload();
  };

  private handleGoHome = (): void => {
    const { isChunkError } = this.state;
    this.handleReset();
    if (this.props.onGoHome) {
      this.props.onGoHome();
      return;
    }
    this.props.navigateHome?.(isChunkError);
  };

  render(): React.ReactNode {
    if (this.state.hasError) {
      return (
        <ErrorFallback
          isChunkError={this.state.isChunkError}
          onReload={this.handleReload}
          onGoHome={this.handleGoHome}
        />
      );
    }
    return this.props.children;
  }
}

const RouterAwareErrorBoundary = (props: ErrorBoundaryProps) => {
  const location = useLocation();
  const navigate = useNavigate();
  const resetKey = `${location.pathname}${location.search}${location.hash}`;

  const navigateHome = (isChunkError: boolean): void => {
    if (isChunkError) {
      window.location.assign(import.meta.env.BASE_URL || "/");
      return;
    }
    navigate("/");
  };

  return <ErrorBoundaryInner {...props} resetKey={resetKey} navigateHome={navigateHome} />;
};

/**
 * Global React error boundary that catches unexpected route/component errors
 * and stale lazy-chunk load failures, rendering a localized recovery UI.
 */
export const ErrorBoundary = (props: ErrorBoundaryProps) => {
  const inRouter = useInRouterContext();
  if (inRouter) {
    return <RouterAwareErrorBoundary {...props} />;
  }
  return <ErrorBoundaryInner {...props} />;
};

export default ErrorBoundary;
