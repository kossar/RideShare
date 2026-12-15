import { zodResolver } from "@hookform/resolvers/zod";
import {
  Alert,
  AlertTitle,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Stack,
  TextField,
} from "@mui/material";
import { useEffect, useMemo } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { type CancelMatchFormValues, createCancelMatchSchema } from "../../validation/schemas";

export const MAX_CANCEL_REASON_LENGTH = 300;
const TWENTY_FOUR_HOURS_MS = 24 * 60 * 60 * 1000;

export function isDepartureWithin24Hours(startAt?: string | null, nowMs = Date.now()): boolean {
  if (!startAt) {
    return false;
  }
  const departureMs = new Date(startAt).getTime();
  if (Number.isNaN(departureMs)) {
    return false;
  }
  const remainingMs = departureMs - nowMs;
  return remainingMs >= 0 && remainingMs < TWENTY_FOUR_HOURS_MS;
}

export function isLateCancellation(
  status?: string | null,
  startAt?: string | null,
  nowMs = Date.now()
): boolean {
  if (status !== "Accepted") {
    return false;
  }
  return isDepartureWithin24Hours(startAt, nowMs);
}

export interface CancelMatchDialogProps {
  open: boolean;
  busy?: boolean;
  matchStatus?: string | null;
  startAt?: string | null;
  onClose: () => void;
  onConfirm: (reason?: string) => void | Promise<void>;
}

const CancelMatchDialog = ({
  open,
  busy = false,
  matchStatus,
  startAt,
  onClose,
  onConfirm,
}: CancelMatchDialogProps) => {
  const { t } = useTranslation();
  const schema = useMemo(() => createCancelMatchSchema(t), [t]);
  const {
    control,
    handleSubmit,
    reset,
    watch,
    formState: { errors },
  } = useForm<CancelMatchFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { reason: "" },
  });

  useEffect(() => {
    if (open) {
      reset({ reason: "" });
    }
  }, [open, reset]);

  const reasonValue = watch("reason") ?? "";
  const lateCancel = isLateCancellation(matchStatus, startAt);

  const handleFormSubmit = handleSubmit(async (values) => {
    if (busy) return;
    const trimmed = values.reason?.trim();
    await onConfirm(trimmed ? trimmed : undefined);
  });

  return (
    <Dialog
      open={open}
      onClose={() => (busy ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="cancel-match-dialog-title"
    >
      <Box component="form" noValidate onSubmit={handleFormSubmit}>
        <DialogTitle id="cancel-match-dialog-title">{t("matching.cancelDialogTitle")}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 0.5 }}>
            {lateCancel ? (
              <Alert severity="warning" variant="outlined">
                <AlertTitle>{t("matching.lateCancelWarningTitle")}</AlertTitle>
                {t("matching.lateCancelWarningBody")}
              </Alert>
            ) : null}

            <DialogContentText>{t("matching.cancelDialogDescription")}</DialogContentText>

            <Controller
              name="reason"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  value={field.value ?? ""}
                  label={t("matching.cancelReasonLabel")}
                  placeholder={t("matching.cancelReasonPlaceholder")}
                  multiline
                  rows={3}
                  fullWidth
                  disabled={busy}
                  error={Boolean(errors.reason)}
                  helperText={
                    errors.reason?.message ?? `${reasonValue.length} / ${MAX_CANCEL_REASON_LENGTH}`
                  }
                  inputProps={{ maxLength: MAX_CANCEL_REASON_LENGTH }}
                />
              )}
            />
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={onClose} disabled={busy}>
            {t("common.back")}
          </Button>
          <Button
            type="submit"
            color="error"
            variant="contained"
            disabled={busy}
            startIcon={busy ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("matching.cancelConfirm")}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  );
};

export default CancelMatchDialog;
