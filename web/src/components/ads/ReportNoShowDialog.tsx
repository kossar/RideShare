import { zodResolver } from "@hookform/resolvers/zod";
import {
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
import { createReportNoShowSchema, type ReportNoShowFormValues } from "../../validation/schemas";

const MAX_REASON_LENGTH = 300;

export interface ReportNoShowDialogProps {
  open: boolean;
  busy?: boolean;
  onClose: () => void;
  onConfirm: (reason?: string) => void | Promise<void>;
}

const ReportNoShowDialog = ({
  open,
  busy = false,
  onClose,
  onConfirm,
}: ReportNoShowDialogProps) => {
  const { t } = useTranslation();
  const schema = useMemo(() => createReportNoShowSchema(t), [t]);
  const {
    control,
    handleSubmit,
    reset,
    watch,
    formState: { errors },
  } = useForm<ReportNoShowFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { reason: "" },
  });

  useEffect(() => {
    if (open) {
      reset({ reason: "" });
    }
  }, [open, reset]);

  const reasonValue = watch("reason") ?? "";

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
      aria-labelledby="report-noshow-dialog-title"
    >
      <Box component="form" noValidate onSubmit={handleFormSubmit}>
        <DialogTitle id="report-noshow-dialog-title">{t("matching.noShowDialogTitle")}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 0.5 }}>
            <DialogContentText>{t("matching.noShowDialogDescription")}</DialogContentText>

            <Controller
              name="reason"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  value={field.value ?? ""}
                  label={t("matching.noShowReasonInputLabel")}
                  placeholder={t("matching.noShowReasonPlaceholder")}
                  multiline
                  rows={3}
                  fullWidth
                  disabled={busy}
                  error={Boolean(errors.reason)}
                  helperText={
                    errors.reason?.message ?? `${reasonValue.length} / ${MAX_REASON_LENGTH}`
                  }
                  inputProps={{ maxLength: MAX_REASON_LENGTH }}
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
            {t("matching.noShowConfirm")}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  );
};

export default ReportNoShowDialog;
