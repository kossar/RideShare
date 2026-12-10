import { Alert, Snackbar, type AlertColor } from "@mui/material";
import React, { createContext, useCallback, useContext, useMemo, useState } from "react";

export interface SnackbarContextValue {
  showSnackbar: (message: string, severity?: AlertColor) => void;
}

const SnackbarContext = createContext<SnackbarContextValue>({
  showSnackbar: () => undefined,
});

export const useSnackbar = () => useContext(SnackbarContext);

interface SnackbarState {
  open: boolean;
  message: string;
  severity: AlertColor;
  key: number;
}

export const SnackbarProvider = ({ children }: { children: React.ReactNode }) => {
  const [state, setState] = useState<SnackbarState>({
    open: false,
    message: "",
    severity: "success",
    key: 0,
  });

  const showSnackbar = useCallback((message: string, severity: AlertColor = "success") => {
    setState((prev) => ({
      open: true,
      message,
      severity,
      key: prev.key + 1,
    }));
  }, []);

  const handleClose = useCallback((_event?: React.SyntheticEvent | Event, reason?: string) => {
    if (reason === "clickaway") {
      return;
    }
    setState((prev) => ({ ...prev, open: false }));
  }, []);

  const value = useMemo(() => ({ showSnackbar }), [showSnackbar]);

  return (
    <SnackbarContext.Provider value={value}>
      {children}
      <Snackbar
        key={state.key}
        open={state.open}
        autoHideDuration={4000}
        onClose={handleClose}
        anchorOrigin={{ vertical: "bottom", horizontal: "center" }}
      >
        <Alert
          onClose={handleClose}
          severity={state.severity}
          variant="filled"
          sx={{ width: "100%" }}
        >
          {state.message}
        </Alert>
      </Snackbar>
    </SnackbarContext.Provider>
  );
};
