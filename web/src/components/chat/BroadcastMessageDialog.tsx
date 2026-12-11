import { zodResolver } from "@hookform/resolvers/zod";
import SendIcon from "@mui/icons-material/Send";
import {
  Alert,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  TextField,
  Typography,
} from "@mui/material";
import { useEffect, useMemo, useState } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { BroadcastOfferMessageResponse } from "../../api/types";
import { TransportService } from "../../services/TransportService";
import {
  CHAT_MESSAGE_MAX_LENGTH,
  type ChatMessageFormValues,
  createChatMessageSchema,
} from "../../validation/schemas";

export interface BroadcastMessageDialogProps {
  open: boolean;
  offerId: string;
  acceptedPassengerCount: number;
  jwt: string;
  onClose: () => void;
  onSent: (response: BroadcastOfferMessageResponse) => void;
}

const BroadcastMessageDialog = ({
  open,
  offerId,
  acceptedPassengerCount,
  jwt,
  onClose,
  onSent,
}: BroadcastMessageDialogProps) => {
  const { t } = useTranslation();
  const [submitError, setSubmitError] = useState<string | null>(null);
  const schema = useMemo(() => createChatMessageSchema(t), [t]);

  const {
    register,
    handleSubmit,
    watch,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<ChatMessageFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { content: "" },
  });

  const contentValue = watch("content") ?? "";

  useEffect(() => {
    if (open) {
      reset({ content: "" });
      setSubmitError(null);
    }
  }, [open, reset]);

  const onSubmit = async (values: ChatMessageFormValues) => {
    if (!offerId || !jwt) return;
    setSubmitError(null);
    const res = await TransportService.broadcastToOffer(
      offerId,
      { content: values.content.trim() },
      jwt
    );
    if (res.ok && res.data) {
      onSent(res.data);
      onClose();
    } else {
      setSubmitError(res.messages?.filter(Boolean).join(" ") || t("chat.broadcastFailed"));
    }
  };

  return (
    <Dialog
      open={open}
      onClose={() => (isSubmitting ? undefined : onClose())}
      fullWidth
      maxWidth="sm"
      aria-labelledby="broadcast-message-dialog-title"
    >
      <form noValidate onSubmit={(e) => void handleSubmit(onSubmit)(e)}>
        <DialogTitle id="broadcast-message-dialog-title">
          {t("chat.broadcastDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText sx={{ mb: 2 }}>
            {t("chat.broadcastDialogDescription", { count: acceptedPassengerCount })}
          </DialogContentText>
          {submitError ? (
            <Alert severity="error" sx={{ mb: 2 }}>
              {submitError}
            </Alert>
          ) : null}
          <TextField
            {...register("content")}
            fullWidth
            multiline
            minRows={3}
            maxRows={6}
            label={t("chat.broadcastPlaceholder")}
            placeholder={t("chat.broadcastPlaceholder")}
            error={Boolean(errors.content)}
            helperText={errors.content?.message}
            inputProps={{ maxLength: CHAT_MESSAGE_MAX_LENGTH }}
            disabled={isSubmitting}
          />
          <Typography
            variant="caption"
            color="text.secondary"
            display="block"
            textAlign="right"
            sx={{ mt: 0.5 }}
          >
            {contentValue.length} / {CHAT_MESSAGE_MAX_LENGTH}
          </Typography>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose} disabled={isSubmitting}>
            {t("common.cancel")}
          </Button>
          <Button
            type="submit"
            variant="contained"
            disabled={isSubmitting}
            endIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : <SendIcon />}
          >
            {t("chat.broadcastSend")}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
};

export default BroadcastMessageDialog;
