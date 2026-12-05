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
  TextField,
} from "@mui/material";
import { FormEvent, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { ModerationService } from "../../services/ModerationService";

const MAX_REASON_LENGTH = 1000;

export interface ReportDialogProps {
  open: boolean;
  targetAdId: string;
  targetAdType: "Need" | "Offer";
  jwt: string;
  onClose: () => void;
  onSubmitted: () => void;
}

const ReportDialog = ({
  open,
  targetAdId,
  targetAdType,
  jwt,
  onClose,
  onSubmitted,
}: ReportDialogProps) => {
  const { t } = useTranslation();
  const [reason, setReason] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (open) {
      setReason("");
      setError(null);
      setSubmitting(false);
    }
  }, [open, targetAdId]);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (submitting) return;
    const trimmed = reason.trim();
    if (!trimmed) {
      setError(t("moderation.reasonRequired"));
      return;
    }

    setSubmitting(true);
    setError(null);

    const res = await ModerationService.createReport(
      {
        targetAdId,
        targetAdType,
        reason: trimmed,
      },
      jwt
    );
    setSubmitting(false);

    if (res.ok) {
      onSubmitted();
      onClose();
    } else {
      setError(res.messages?.filter(Boolean).join(" ") || t("moderation.submitFailed"));
    }
  };

  return (
    <Dialog
      open={open}
      onClose={() => (submitting ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="report-dialog-title"
    >
      <Box component="form" noValidate onSubmit={handleSubmit}>
        <DialogTitle id="report-dialog-title">{t("moderation.dialogTitle")}</DialogTitle>
        <DialogContent>
          <DialogContentText sx={{ mb: 2 }}>{t("moderation.dialogDescription")}</DialogContentText>
          {error ? (
            <Alert severity="error" sx={{ mb: 2 }}>
              {error}
            </Alert>
          ) : null}
          <TextField
            required
            label={t("moderation.reasonLabel")}
            placeholder={t("moderation.reasonPlaceholder")}
            multiline
            rows={4}
            fullWidth
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            inputProps={{ maxLength: MAX_REASON_LENGTH }}
            helperText={`${reason.length} / ${MAX_REASON_LENGTH}`}
            disabled={submitting}
          />
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2 }}>
          <Button onClick={onClose} disabled={submitting}>
            {t("common.cancel")}
          </Button>
          <Button
            type="submit"
            variant="contained"
            color="error"
            disabled={submitting || !reason.trim()}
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
