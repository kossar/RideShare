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
import { createDisputeNoShowSchema, type DisputeNoShowFormValues } from "../../validation/schemas";

const MAX_REASON_LENGTH = 500;

export interface DisputeNoShowDialogProps {
  open: boolean;
  busy?: boolean;
  onClose: () => void;
  onConfirm: (reason: string) => void | Promise<void>;
}

const DisputeNoShowDialog = ({
  open,
  busy = false,
  onClose,
  onConfirm,
}: DisputeNoShowDialogProps) => {
  const { t } = useTranslation();
  const schema = useMemo(() => createDisputeNoShowSchema(t), [t]);
  const {
    control,
    handleSubmit,
    reset,
    watch,
    formState: { errors },
  } = useForm<DisputeNoShowFormValues>({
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
    await onConfirm(values.reason.trim());
  });

  return (
    <Dialog
      open={open}
      onClose={() => (busy ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="dispute-noshow-dialog-title"
    >
      <Box component="form" noValidate onSubmit={handleFormSubmit}>
        <DialogTitle id="dispute-noshow-dialog-title">
          {t("matching.disputeNoShowDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 0.5 }}>
            <DialogContentText>{t("matching.disputeNoShowDialogDescription")}</DialogContentText>

            <Controller
              name="reason"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  required
                  value={field.value ?? ""}
                  label={t("matching.disputeNoShowReasonInputLabel")}
                  placeholder={t("matching.disputeNoShowReasonPlaceholder")}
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
            color="warning"
            variant="contained"
            disabled={busy || !reasonValue.trim()}
            startIcon={busy ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("matching.disputeNoShowConfirm")}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  );
};

export default DisputeNoShowDialog;
