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
  Typography,
} from "@mui/material";
import { useMemo } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { type CancelMatchFormValues, createCancelMatchSchema } from "../../validation/schemas";
import { MAX_CANCEL_REASON_LENGTH } from "./CancelMatchDialog";

export interface DeleteListingDialogProps {
  open: boolean;
  busy?: boolean;
  titleId: string;
  title: string;
  description: string;
  affectedMatchCount: number;
  affectedMatchesWarning?: string;
  zeroMatchCountText?: string;
  showLateCancelWarning: boolean;
  lateCancelWarningBody: string;
  reasonPlaceholder: string;
  onClose: () => void;
  onConfirm: (reason?: string) => void | Promise<void>;
}

type DeleteListingDialogFormProps = Omit<DeleteListingDialogProps, "open">;

const DeleteListingDialogForm = ({
  busy = false,
  titleId,
  title,
  description,
  affectedMatchCount,
  affectedMatchesWarning,
  zeroMatchCountText,
  showLateCancelWarning,
  lateCancelWarningBody,
  reasonPlaceholder,
  onClose,
  onConfirm,
}: DeleteListingDialogFormProps) => {
  const { t } = useTranslation();
  const schema = useMemo(() => createCancelMatchSchema(t), [t]);
  const {
    control,
    handleSubmit,
    watch,
    formState: { errors },
  } = useForm<CancelMatchFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { reason: "" },
  });

  const reasonValue = watch("reason") ?? "";
  const hasAffectedMatches = affectedMatchCount > 0;

  const handleFormSubmit = handleSubmit(async (values) => {
    if (busy) return;
    const trimmed = values.reason?.trim();
    await onConfirm(trimmed ? trimmed : undefined);
  });

  return (
    <Box component="form" noValidate onSubmit={handleFormSubmit}>
      <DialogTitle id={titleId}>{title}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 0.5 }}>
          {hasAffectedMatches && showLateCancelWarning ? (
            <Alert severity="warning" variant="outlined">
              <AlertTitle>{t("matching.lateCancelWarningTitle")}</AlertTitle>
              {lateCancelWarningBody}
            </Alert>
          ) : null}

          <DialogContentText>{description}</DialogContentText>

          {hasAffectedMatches && affectedMatchesWarning ? (
            <Alert severity="warning">{affectedMatchesWarning}</Alert>
          ) : zeroMatchCountText ? (
            <Typography variant="body2" color="text.secondary">
              {zeroMatchCountText}
            </Typography>
          ) : null}

          {hasAffectedMatches ? (
            <Controller
              name="reason"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  value={field.value ?? ""}
                  label={t("matching.cancelReasonLabel")}
                  placeholder={reasonPlaceholder}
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
          ) : null}
        </Stack>
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose} disabled={busy}>
          {t("common.cancel")}
        </Button>
        <Button
          type="submit"
          color="error"
          variant="contained"
          disabled={busy}
          startIcon={busy ? <CircularProgress size={16} color="inherit" /> : null}
        >
          {t("common.delete")}
        </Button>
      </DialogActions>
    </Box>
  );
};

const DeleteListingDialog = ({
  open,
  busy = false,
  titleId,
  onClose,
  ...rest
}: DeleteListingDialogProps) => (
  <Dialog
    open={open}
    onClose={() => (busy ? undefined : onClose())}
    maxWidth="xs"
    fullWidth
    aria-labelledby={titleId}
  >
    <DeleteListingDialogForm busy={busy} titleId={titleId} onClose={onClose} {...rest} />
  </Dialog>
);

export default DeleteListingDialog;
