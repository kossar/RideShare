import { zodResolver } from "@hookform/resolvers/zod";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  MenuItem,
  Stack,
  TextField,
} from "@mui/material";
import { useEffect, useMemo, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { z } from "zod";
import type { CreateReportRequest, ReportCategory } from "../../api/types";
import { ModerationService } from "../../services/ModerationService";
import {
  createReportSchema,
  REPORT_CATEGORIES,
  type ReportFormValues,
} from "../../validation/schemas";

const MAX_REASON_LENGTH = 1000;

export interface ReportDialogProps {
  open: boolean;
  targetAdId?: string | null;
  targetAdType?: "Need" | "Offer" | null;
  targetUserId?: string | null;
  targetUserName?: string | null;
  targetReviewId?: string | null;
  defaultCategory?: ReportCategory;
  jwt: string;
  onClose: () => void;
  onSubmitted: () => void;
}

const ReportDialog = ({
  open,
  targetAdId,
  targetAdType,
  targetUserId,
  targetUserName,
  targetReviewId,
  defaultCategory,
  jwt,
  onClose,
  onSubmitted,
}: ReportDialogProps) => {
  const { t } = useTranslation();
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  const schema = useMemo(() => createReportSchema(t), [t]);
  const {
    control,
    handleSubmit,
    reset,
    watch,
    formState: { errors },
  } = useForm<z.input<typeof schema>, unknown, ReportFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      category: defaultCategory ?? "",
      reason: "",
    },
  });

  useEffect(() => {
    if (open) {
      reset({
        category: defaultCategory ?? "",
        reason: "",
      });
      setSubmitError(null);
      setSubmitting(false);
    }
  }, [defaultCategory, open, reset, targetAdId, targetReviewId, targetUserId]);

  const reasonValue = watch("reason") ?? "";
  const categoryValue = watch("category") ?? "";
  const hasTarget = Boolean((targetAdId && targetAdType) || targetUserId || targetReviewId);

  const onSubmit = handleSubmit(async (values) => {
    if (submitting || !hasTarget) return;

    setSubmitting(true);
    setSubmitError(null);

    const payload: CreateReportRequest = {
      category: values.category as ReportCategory,
      reason: values.reason.trim(),
      ...(targetReviewId
        ? { targetReviewId }
        : targetAdId && targetAdType
          ? { targetAdId, targetAdType }
          : targetUserId
            ? { targetUserId }
            : {}),
    };

    const res = await ModerationService.createReport(payload, jwt);
    setSubmitting(false);

    if (res.ok) {
      onSubmitted();
      onClose();
    } else {
      setSubmitError(res.messages?.filter(Boolean).join(" ") || t("moderation.submitFailed"));
    }
  });

  const descriptionText = targetReviewId
    ? t("moderation.reportReviewDescription")
    : targetAdId && targetAdType
      ? t("moderation.dialogDescription")
      : targetUserName?.trim()
        ? t("moderation.reportUserDescription", { name: targetUserName.trim() })
        : t("moderation.reportUserGenericDescription");

  return (
    <Dialog
      open={open}
      onClose={() => (submitting ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="report-dialog-title"
    >
      <Box component="form" noValidate onSubmit={onSubmit}>
        <DialogTitle id="report-dialog-title">{t("moderation.dialogTitle")}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 0.5 }}>
            <DialogContentText>{descriptionText}</DialogContentText>
            {submitError ? <Alert severity="error">{submitError}</Alert> : null}
            <Controller
              name="category"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  select
                  required
                  fullWidth
                  label={t("moderation.categoryLabel")}
                  value={field.value ?? ""}
                  disabled={submitting}
                  error={Boolean(errors.category)}
                  helperText={errors.category?.message}
                  SelectProps={{
                    displayEmpty: true,
                  }}
                  InputLabelProps={{ shrink: true }}
                >
                  <MenuItem value="" disabled>
                    {t("moderation.categoryPlaceholder")}
                  </MenuItem>
                  {REPORT_CATEGORIES.map((category) => (
                    <MenuItem key={category} value={category}>
                      {t(`moderation.categories.${category}`)}
                    </MenuItem>
                  ))}
                </TextField>
              )}
            />
            <Controller
              name="reason"
              control={control}
              render={({ field }) => (
                <TextField
                  {...field}
                  required
                  label={t("moderation.reasonLabel")}
                  placeholder={t("moderation.reasonPlaceholder")}
                  multiline
                  rows={4}
                  fullWidth
                  value={field.value ?? ""}
                  inputProps={{ maxLength: MAX_REASON_LENGTH }}
                  error={Boolean(errors.reason)}
                  helperText={
                    errors.reason?.message ?? `${reasonValue.length} / ${MAX_REASON_LENGTH}`
                  }
                  disabled={submitting}
                />
              )}
            />
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={onClose} disabled={submitting}>
            {t("common.cancel")}
          </Button>
          <Button
            type="submit"
            variant="contained"
            color="error"
            disabled={submitting || !hasTarget || !categoryValue || !reasonValue.trim()}
            startIcon={submitting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("moderation.submit")}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  );
};

export default ReportDialog;
