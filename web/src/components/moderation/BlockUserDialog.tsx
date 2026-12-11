import {
  Alert,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
} from "@mui/material";
import { useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import type { BlockedUserModel } from "../../api/types";
import { AccountService } from "../../services/AccountService";

export interface BlockUserDialogProps {
  open: boolean;
  targetUserId: string | null;
  targetUserName?: string | null;
  jwt: string;
  onClose: () => void;
  onBlocked: (result?: BlockedUserModel) => void;
}

const BlockUserDialog = ({
  open,
  targetUserId,
  targetUserName,
  jwt,
  onClose,
  onBlocked,
}: BlockUserDialogProps) => {
  const { t } = useTranslation();
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (open) {
      setError(null);
      setSubmitting(false);
    }
  }, [open, targetUserId]);

  const handleConfirm = async () => {
    if (!targetUserId || !jwt || submitting) return;
    setSubmitting(true);
    setError(null);
    const res = await AccountService.blockUser(targetUserId, jwt);
    setSubmitting(false);

    if (res.ok) {
      onBlocked(res.data);
      onClose();
    } else {
      setError(res.messages?.filter(Boolean).join(" ") || t("moderation.blockFailed"));
    }
  };

  const displayName = targetUserName?.trim() || t("common.user");

  return (
    <Dialog
      open={open}
      onClose={() => (submitting ? undefined : onClose())}
      maxWidth="xs"
      fullWidth
      aria-labelledby="block-user-dialog-title"
    >
      <DialogTitle id="block-user-dialog-title">{t("moderation.blockDialogTitle")}</DialogTitle>
      <DialogContent>
        <DialogContentText sx={{ mb: error ? 2 : 0 }}>
          {t("moderation.blockDialogDescription", { name: displayName })}
        </DialogContentText>
        {error ? <Alert severity="error">{error}</Alert> : null}
      </DialogContent>
      <DialogActions sx={{ px: 3, pb: 2 }}>
        <Button onClick={onClose} disabled={submitting}>
          {t("common.cancel")}
        </Button>
        <Button
          onClick={() => void handleConfirm()}
          variant="contained"
          color="error"
          disabled={submitting}
          startIcon={submitting ? <CircularProgress size={16} color="inherit" /> : null}
        >
          {t("moderation.blockConfirm")}
        </Button>
      </DialogActions>
    </Dialog>
  );
};

export default BlockUserDialog;
