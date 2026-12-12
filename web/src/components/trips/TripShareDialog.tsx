import ContentCopyIcon from "@mui/icons-material/ContentCopyOutlined";
import LinkOffIcon from "@mui/icons-material/LinkOffOutlined";
import ShareIcon from "@mui/icons-material/ShareOutlined";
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
  IconButton,
  InputAdornment,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { TripShareLinkModel } from "../../api/types";
import { useSnackbar } from "../../context/SnackbarContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { TransportService } from "../../services/TransportService";

export interface TripShareDialogProps {
  open: boolean;
  transportId: string | null;
  routeLabel?: string;
  jwt: string;
  onClose: () => void;
}

function resolvePublicShareUrl(link: TripShareLinkModel): string {
  if (typeof window !== "undefined" && link.sharePath) {
    const base = (import.meta.env.BASE_URL || "/").replace(/\/$/, "");
    return new URL(`${base}${link.sharePath}`, window.location.origin).toString();
  }
  return link.shareUrl;
}

const TripShareDialog = ({ open, transportId, routeLabel, jwt, onClose }: TripShareDialogProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { showSnackbar } = useSnackbar();

  const [loading, setLoading] = useState(false);
  const [revoking, setRevoking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [shareLink, setShareLink] = useState<TripShareLinkModel | null>(null);
  const [revoked, setRevoked] = useState(false);

  const fetchOrCreateLink = useCallback(async () => {
    if (!transportId || !jwt) return;
    setLoading(true);
    setError(null);
    setRevoked(false);

    const res = await TransportService.createOrGetShareLink(transportId, jwt);
    setLoading(false);

    if (res.ok && res.data) {
      setShareLink(res.data);
    } else {
      setError(res.messages?.filter(Boolean).join(" ") || t("trips.shareCreateFailed"));
    }
  }, [jwt, t, transportId]);

  useEffect(() => {
    if (open && transportId) {
      setShareLink(null);
      setRevoked(false);
      setError(null);
      void fetchOrCreateLink();
    }
  }, [fetchOrCreateLink, open, transportId]);

  const handleCopy = async () => {
    if (!shareLink) return;
    const url = resolvePublicShareUrl(shareLink);

    let copied = false;
    try {
      if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(url);
        copied = true;
      }
    } catch {
      copied = false;
    }

    if (!copied && typeof document !== "undefined") {
      const textarea = document.createElement("textarea");
      textarea.value = url;
      textarea.setAttribute("readonly", "");
      textarea.style.position = "fixed";
      textarea.style.opacity = "0";
      document.body.appendChild(textarea);
      textarea.select();
      try {
        copied = document.execCommand("copy");
      } catch {
        copied = false;
      } finally {
        document.body.removeChild(textarea);
      }
    }

    if (copied) {
      showSnackbar(t("trips.shareCopied"), "success");
    } else {
      showSnackbar(t("trips.shareCopyFailed"), "error");
    }
  };

  const handleRevoke = async () => {
    if (!transportId || !jwt) return;
    setRevoking(true);
    setError(null);
    const res = await TransportService.revokeShareLink(transportId, jwt);
    setRevoking(false);

    if (res.ok) {
      setShareLink(null);
      setRevoked(true);
      showSnackbar(t("trips.shareRevoked"), "success");
    } else {
      setError(res.messages?.filter(Boolean).join(" ") || t("trips.shareRevokeFailed"));
    }
  };

  const publicUrl = shareLink ? resolvePublicShareUrl(shareLink) : "";

  return (
    <Dialog
      open={open}
      onClose={loading || revoking ? undefined : onClose}
      maxWidth="sm"
      fullWidth
      aria-labelledby="trip-share-dialog-title"
    >
      <DialogTitle id="trip-share-dialog-title">
        <Stack direction="row" spacing={1} alignItems="center">
          <ShareIcon color="primary" fontSize="small" />
          <span>{t("trips.shareDialogTitle")}</span>
        </Stack>
      </DialogTitle>
      <DialogContent>
        <DialogContentText sx={{ mb: 2 }}>
          {routeLabel
            ? t("trips.shareDialogDescriptionWithRoute", { route: routeLabel })
            : t("trips.shareDialogDescription")}
        </DialogContentText>

        {error ? (
          <Alert severity="error" sx={{ mb: 2 }}>
            {error}
          </Alert>
        ) : null}

        {loading ? (
          <Box sx={{ display: "flex", justifyContent: "center", py: 3 }}>
            <CircularProgress size={28} />
          </Box>
        ) : revoked ? (
          <Alert
            severity="info"
            action={
              <Button color="inherit" size="small" onClick={() => void fetchOrCreateLink()}>
                {t("trips.shareCreateNew")}
              </Button>
            }
          >
            {t("trips.shareRevokedNotice")}
          </Alert>
        ) : shareLink ? (
          <Stack spacing={1.5}>
            <TextField
              fullWidth
              size="small"
              label={t("trips.shareLinkLabel")}
              value={publicUrl}
              InputProps={{
                readOnly: true,
                endAdornment: (
                  <InputAdornment position="end">
                    <Tooltip title={t("trips.shareCopyButton")}>
                      <IconButton
                        aria-label={t("trips.shareCopyButton")}
                        onClick={() => void handleCopy()}
                        edge="end"
                      >
                        <ContentCopyIcon fontSize="small" />
                      </IconButton>
                    </Tooltip>
                  </InputAdornment>
                ),
              }}
            />
            <Typography variant="caption" color="text.secondary">
              {t("trips.shareExpiresHint", {
                date: ToTextHelper.dateToText(shareLink.expiresAtUtc, lang),
              })}
            </Typography>
            <Alert severity="info" variant="outlined">
              {t("trips.sharePrivacyNotice")}
            </Alert>
          </Stack>
        ) : null}
      </DialogContent>
      <DialogActions sx={{ justifyContent: "space-between", px: 3, pb: 2 }}>
        {shareLink && !loading ? (
          <Button
            color="error"
            variant="outlined"
            size="small"
            disabled={revoking}
            startIcon={
              revoking ? (
                <CircularProgress size={16} color="inherit" />
              ) : (
                <LinkOffIcon fontSize="small" />
              )
            }
            onClick={() => void handleRevoke()}
          >
            {t("trips.shareRevokeButton")}
          </Button>
        ) : (
          <span />
        )}
        <Stack direction="row" spacing={1}>
          {shareLink && !loading ? (
            <Button
              variant="contained"
              size="small"
              startIcon={<ContentCopyIcon fontSize="small" />}
              onClick={() => void handleCopy()}
            >
              {t("trips.shareCopyButton")}
            </Button>
          ) : null}
          <Button onClick={onClose} disabled={revoking}>
            {t("common.close")}
          </Button>
        </Stack>
      </DialogActions>
    </Dialog>
  );
};

export default TripShareDialog;
