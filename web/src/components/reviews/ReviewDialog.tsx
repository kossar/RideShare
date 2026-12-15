import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Rating,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { FormEvent, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { ReviewModel } from "../../api/types";
import { ReviewService } from "../../services/ReviewService";

const MAX_COMMENT_LENGTH = 500;

export interface ReviewDialogProps {
  open: boolean;
  transportId: string | null;
  counterpartName?: string | null;
  routeLabel?: string | null;
  jwt: string;
  onClose: () => void;
  onSubmitted: (transportId: string, review?: ReviewModel) => void;
}

const ReviewDialog = ({
  open,
  transportId,
  counterpartName,
  routeLabel,
  jwt,
  onClose,
  onSubmitted,
}: ReviewDialogProps) => {
  const { t } = useTranslation();
  const [rating, setRating] = useState<number | null>(5);
  const [comment, setComment] = useState("");
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (open) {
      setRating(5);
      setComment("");
      setError(null);
      setSubmitting(false);
    }
  }, [open, transportId]);

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    if (!transportId || !jwt || submitting) return;
    if (!rating || rating < 1 || rating > 5) {
      setError(t("reviews.ratingRequired"));
      return;
    }

    setSubmitting(true);
    setError(null);

    const res = await ReviewService.create(
      {
        transportId,
        rating,
        comment: comment.trim() || null,
      },
      jwt
    );
    setSubmitting(false);

    if (res.ok) {
      onSubmitted(transportId, res.data);
      onClose();
    } else {
      setError(res.messages?.filter(Boolean).join(" ") || t("reviews.submitFailed"));
    }
  };

  return (
    <Dialog
      open={open}
      onClose={() => (submitting ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="review-dialog-title"
    >
      <Box component="form" noValidate onSubmit={handleSubmit}>
        <DialogTitle id="review-dialog-title">{t("reviews.dialogTitle")}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 0.5 }}>
            {counterpartName || routeLabel ? (
              <Box>
                {counterpartName ? (
                  <Typography variant="subtitle2" fontWeight={700}>
                    {counterpartName}
                  </Typography>
                ) : null}
                {routeLabel ? (
                  <Typography variant="caption" color="text.secondary">
                    {routeLabel}
                  </Typography>
                ) : null}
              </Box>
            ) : null}

            {error ? <Alert severity="error">{error}</Alert> : null}

            <Alert severity="info" variant="outlined">
              {t("reviews.blindWindowInfo")}
            </Alert>

            <Box>
              <Typography component="legend" variant="body2" fontWeight={600} sx={{ mb: 0.5 }}>
                {t("reviews.ratingLabel")}
              </Typography>
              <Rating
                name="ride-rating"
                value={rating}
                onChange={(_, value) => setRating(value)}
                size="large"
              />
            </Box>

            <TextField
              label={t("reviews.commentLabel")}
              placeholder={t("reviews.commentPlaceholder")}
              multiline
              rows={3}
              fullWidth
              value={comment}
              onChange={(e) => setComment(e.target.value)}
              inputProps={{ maxLength: MAX_COMMENT_LENGTH }}
              helperText={`${comment.length} / ${MAX_COMMENT_LENGTH}`}
              disabled={submitting}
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
            disabled={submitting || !rating}
            startIcon={submitting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("reviews.submit")}
          </Button>
        </DialogActions>
      </Box>
    </Dialog>
  );
};

export default ReviewDialog;
