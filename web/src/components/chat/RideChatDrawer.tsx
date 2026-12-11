import BlockIcon from "@mui/icons-material/BlockOutlined";
import CloseIcon from "@mui/icons-material/Close";
import FlagIcon from "@mui/icons-material/FlagOutlined";
import RefreshIcon from "@mui/icons-material/Refresh";
import SendIcon from "@mui/icons-material/Send";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Divider,
  Drawer,
  IconButton,
  Paper,
  Skeleton,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { FormEvent, KeyboardEvent, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { ChatMessageModel } from "../../api/types";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { RealtimeService } from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";
import BlockUserDialog from "../moderation/BlockUserDialog";
import ReportDialog from "../moderation/ReportDialog";

const MAX_MESSAGE_LENGTH = 1000;
export const POLL_INTERVAL_MS = 5000;

const mergeMessages = (
  prev: ChatMessageModel[],
  loaded: ChatMessageModel[],
  activeTransportId: string
): ChatMessageModel[] => {
  const loadedIds = new Set(loaded.map((m) => m.id));
  const preserved = prev.filter((m) => m.transportId === activeTransportId && !loadedIds.has(m.id));
  if (preserved.length === 0) {
    return loaded;
  }

  return [...loaded, ...preserved].sort((a, b) => {
    const aTime = Date.parse(a.createdAt);
    const bTime = Date.parse(b.createdAt);
    if (Number.isNaN(aTime) || Number.isNaN(bTime) || aTime === bTime) {
      return 0;
    }
    return aTime - bTime;
  });
};

export interface RideChatDrawerProps {
  open: boolean;
  transportId: string | null;
  counterpartUserId?: string | null;
  counterpartName?: string | null;
  subtitle?: string | null;
  readOnly?: boolean;
  jwt: string;
  onClose: () => void;
  onMessagesRead?: (transportId: string) => void;
}

const RideChatDrawer = ({
  open,
  transportId,
  counterpartUserId,
  counterpartName,
  subtitle,
  readOnly = false,
  jwt,
  onClose,
  onMessagesRead,
}: RideChatDrawerProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);

  const [messages, setMessages] = useState<ChatMessageModel[]>([]);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [sendError, setSendError] = useState<string | null>(null);
  const [draft, setDraft] = useState("");
  const [sending, setSending] = useState(false);
  const [blockDialogOpen, setBlockDialogOpen] = useState(false);
  const [userBlocked, setUserBlocked] = useState(false);
  const [blockUpcomingAcceptedWarning, setBlockUpcomingAcceptedWarning] = useState(false);
  const [reportDialogOpen, setReportDialogOpen] = useState(false);
  const [reportSuccess, setReportSuccess] = useState(false);
  const [liveReadOnly, setLiveReadOnly] = useState(false);
  const [realtimeConnected, setRealtimeConnected] = useState(
    () => RealtimeService.getStatus() === "connected"
  );
  const [rideJoined, setRideJoined] = useState(false);

  const tokenRef = useRef(jwt);
  tokenRef.current = jwt;
  const hasToken = Boolean(jwt);
  const currentUserId = useMemo(() => getUserIdFromToken(jwt), [jwt]);
  const effectiveReadOnly = readOnly || liveReadOnly;

  const requestIdRef = useRef(0);
  const sessionIdRef = useRef(0);
  const markReadInFlightRef = useRef<string | null>(null);
  const bottomRef = useRef<HTMLDivElement | null>(null);
  const onMessagesReadRef = useRef(onMessagesRead);
  onMessagesReadRef.current = onMessagesRead;

  const markMessagesRead = useCallback(
    async (targetTransportId: string) => {
      const token = tokenRef.current;
      if (
        !hasToken ||
        !token ||
        getUserIdFromToken(token) !== currentUserId ||
        markReadInFlightRef.current === targetTransportId
      ) {
        return;
      }

      const activeSessionId = sessionIdRef.current;
      markReadInFlightRef.current = targetTransportId;
      try {
        const res = await TransportService.markMessagesRead(targetTransportId, token);
        if (activeSessionId !== sessionIdRef.current) {
          return;
        }
        if (res.ok) {
          onMessagesReadRef.current?.(targetTransportId);
        }
      } finally {
        if (markReadInFlightRef.current === targetTransportId) {
          markReadInFlightRef.current = null;
        }
      }
    },
    [currentUserId, hasToken]
  );

  const fetchMessages = useCallback(
    async (silent = false) => {
      const token = tokenRef.current;
      if (!transportId || !hasToken || !token) return;
      const activeSessionId = sessionIdRef.current;
      const reqId = ++requestIdRef.current;
      if (!silent) {
        setLoading(true);
        setLoadError(null);
      }

      const res = await TransportService.getMessages(transportId, token);
      if (reqId !== requestIdRef.current || activeSessionId !== sessionIdRef.current) return;

      if (res.ok && res.data) {
        const loaded = res.data.items ?? [];
        setMessages((prev) => mergeMessages(prev, loaded, transportId));
        setLoadError(null);
        const hasUnreadIncoming = loaded.some((m) => !m.isOwnMessage && !m.readAt);
        if (hasUnreadIncoming) {
          void markMessagesRead(transportId);
        } else {
          onMessagesReadRef.current?.(transportId);
        }
      } else if (!silent) {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }

      if (!silent) {
        setLoading(false);
      }
    },
    [hasToken, markMessagesRead, transportId]
  );

  useEffect(() => {
    sessionIdRef.current += 1;
    markReadInFlightRef.current = null;
    setSending(false);
    setBlockDialogOpen(false);
    setUserBlocked(false);
    setBlockUpcomingAcceptedWarning(false);
    setReportDialogOpen(false);
    setReportSuccess(false);
    setLiveReadOnly(false);
    setRideJoined(false);
    setMessages([]);
    if (!open || !transportId) {
      setLoadError(null);
      setSendError(null);
      setDraft("");
      return;
    }

    void fetchMessages(false);

    const token = tokenRef.current;
    if (!hasToken || !token) {
      return () => {
        sessionIdRef.current += 1;
        requestIdRef.current += 1;
      };
    }

    const unsubStatus = RealtimeService.onStatusChange((status) => {
      setRealtimeConnected(status === "connected");
    });
    const unsubChat = RealtimeService.subscribeRideChat(
      token,
      transportId,
      (incoming) => {
        const isOwn = currentUserId
          ? incoming.senderId === currentUserId
          : Boolean(incoming.isOwnMessage);
        setMessages((prev) =>
          prev.some((m) => m.id === incoming.id)
            ? prev
            : [...prev, { ...incoming, isOwnMessage: isOwn }]
        );
        if (!isOwn) {
          void markMessagesRead(transportId);
        }
      },
      setRideJoined
    );
    const unsubMatchStatus = RealtimeService.subscribeMatchStatusChanged(token, (event) => {
      if (
        event.transportId === transportId &&
        (event.status === "Denied" ||
          event.status === "Cancelled" ||
          event.status === "Expired" ||
          event.status === "NoShow")
      ) {
        setLiveReadOnly(true);
      }
    });
    const unsubReconnect = RealtimeService.onReconnected(() => {
      void fetchMessages(true);
    });

    return () => {
      sessionIdRef.current += 1;
      requestIdRef.current += 1;
      unsubStatus();
      unsubChat();
      unsubMatchStatus();
      unsubReconnect();
    };
  }, [currentUserId, fetchMessages, hasToken, markMessagesRead, open, transportId]);

  const isRealtimeLive = realtimeConnected && rideJoined;

  useEffect(() => {
    if (!open || !transportId || !hasToken || isRealtimeLive) {
      return;
    }

    const intervalId = window.setInterval(() => {
      if (document.visibilityState !== "hidden") {
        void fetchMessages(true);
      }
    }, POLL_INTERVAL_MS);

    return () => {
      window.clearInterval(intervalId);
    };
  }, [fetchMessages, hasToken, isRealtimeLive, open, transportId]);

  useEffect(() => {
    if (open && messages.length > 0 && typeof bottomRef.current?.scrollIntoView === "function") {
      bottomRef.current.scrollIntoView({ behavior: "smooth" });
    }
  }, [messages.length, open]);

  const submitMessage = async () => {
    const token = tokenRef.current;
    if (!transportId || !token || effectiveReadOnly || sending) return;
    const trimmed = draft.trim();
    if (!trimmed || trimmed.length > MAX_MESSAGE_LENGTH) return;

    const activeSessionId = sessionIdRef.current;
    setSending(true);
    setSendError(null);

    const res = await TransportService.sendMessage(transportId, { content: trimmed }, token);
    if (activeSessionId !== sessionIdRef.current) return;

    setSending(false);

    if (res.ok && res.data) {
      const created = res.data;
      setDraft("");
      setMessages((prev) => (prev.some((m) => m.id === created.id) ? prev : [...prev, created]));
    } else {
      setSendError(res.messages?.filter(Boolean).join(" ") || t("chat.sendFailed"));
    }
  };

  const handleFormSubmit = (e: FormEvent) => {
    e.preventDefault();
    void submitMessage();
  };

  const handleKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === "Enter" && !e.shiftKey) {
      e.preventDefault();
      void submitMessage();
    }
  };

  const resolvedCounterpartId =
    counterpartUserId || messages.find((m) => !m.isOwnMessage)?.senderId || null;

  const headerTitle = counterpartName?.trim()
    ? t("chat.withCounterpart", { name: counterpartName.trim() })
    : t("chat.title");

  return (
    <Drawer
      anchor="right"
      open={open}
      onClose={onClose}
      PaperProps={{
        sx: {
          width: { xs: "100%", sm: 420 },
          display: "flex",
          flexDirection: "column",
        },
      }}
    >
      <Box sx={{ px: 2.5, py: 2 }}>
        <Stack direction="row" alignItems="center" justifyContent="space-between" spacing={1}>
          <Box sx={{ minWidth: 0 }}>
            <Typography variant="h6" noWrap>
              {headerTitle}
            </Typography>
            {subtitle ? (
              <Typography variant="caption" color="text.secondary" noWrap display="block">
                {subtitle}
              </Typography>
            ) : null}
          </Box>
          <Stack direction="row" spacing={0.5}>
            {resolvedCounterpartId ? (
              <Tooltip title={t("moderation.reportUserButton")}>
                <IconButton
                  size="small"
                  color="error"
                  aria-label={t("moderation.reportUserButton")}
                  onClick={() => setReportDialogOpen(true)}
                >
                  <FlagIcon fontSize="small" />
                </IconButton>
              </Tooltip>
            ) : null}
            {resolvedCounterpartId && !userBlocked ? (
              <Tooltip title={t("moderation.blockButton")}>
                <IconButton
                  size="small"
                  color="error"
                  aria-label={t("moderation.blockButton")}
                  onClick={() => setBlockDialogOpen(true)}
                >
                  <BlockIcon fontSize="small" />
                </IconButton>
              </Tooltip>
            ) : null}
            <Tooltip title={t("chat.refresh")}>
              <span>
                <IconButton
                  size="small"
                  aria-label={t("chat.refresh")}
                  onClick={() => void fetchMessages(false)}
                  disabled={loading || !transportId}
                >
                  <RefreshIcon fontSize="small" />
                </IconButton>
              </span>
            </Tooltip>
            <Tooltip title={t("chat.close")}>
              <IconButton size="small" aria-label={t("chat.close")} onClick={onClose}>
                <CloseIcon fontSize="small" />
              </IconButton>
            </Tooltip>
          </Stack>
        </Stack>
      </Box>

      <Divider />

      <Box
        sx={{
          flexGrow: 1,
          overflowY: "auto",
          px: 2.5,
          py: 2,
          display: "flex",
          flexDirection: "column",
          gap: 1.5,
        }}
      >
        {loading ? (
          <Stack spacing={1.5}>
            <Skeleton variant="rounded" height={56} width="75%" />
            <Skeleton variant="rounded" height={56} width="75%" sx={{ alignSelf: "flex-end" }} />
            <Skeleton variant="rounded" height={56} width="65%" />
          </Stack>
        ) : loadError !== null ? (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void fetchMessages(false)}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("chat.loadFailed")}
          </Alert>
        ) : messages.length === 0 ? (
          <Box sx={{ my: "auto", textAlign: "center", px: 2 }}>
            <Typography variant="body2" color="text.secondary">
              {t("chat.emptyState")}
            </Typography>
          </Box>
        ) : (
          messages.map((msg) => {
            const isOwn = Boolean(msg.isOwnMessage);
            return (
              <Box
                key={msg.id}
                sx={{
                  display: "flex",
                  flexDirection: "column",
                  alignItems: isOwn ? "flex-end" : "flex-start",
                }}
              >
                <Typography variant="caption" color="text.secondary" sx={{ px: 0.75, mb: 0.25 }}>
                  {isOwn ? t("chat.you") : msg.senderName || t("common.user")}
                  {msg.createdAt ? ` · ${ToTextHelper.dateToText(msg.createdAt, lang)}` : ""}
                </Typography>
                <Paper
                  elevation={0}
                  sx={{
                    px: 1.75,
                    py: 1,
                    maxWidth: "85%",
                    borderRadius: 2.5,
                    bgcolor: isOwn ? "primary.main" : "action.hover",
                    color: isOwn ? "primary.contrastText" : "text.primary",
                    border: isOwn ? "none" : 1,
                    borderColor: "divider",
                  }}
                >
                  <Typography
                    variant="body2"
                    sx={{ whiteSpace: "pre-wrap", wordBreak: "break-word" }}
                  >
                    {msg.content}
                  </Typography>
                </Paper>
              </Box>
            );
          })
        )}
        <div ref={bottomRef} />
      </Box>

      <Divider />

      <Box sx={{ p: 2 }}>
        {reportSuccess ? (
          <Alert severity="success" onClose={() => setReportSuccess(false)} sx={{ mb: 1.5 }}>
            {t("moderation.submitSuccess")}
          </Alert>
        ) : null}
        {userBlocked ? (
          <Stack spacing={1}>
            <Alert severity="info" variant="outlined">
              {t("moderation.blockedChatNotice")}
            </Alert>
            {blockUpcomingAcceptedWarning ? (
              <Alert severity="warning">{t("moderation.blockUpcomingAcceptedWarning")}</Alert>
            ) : null}
          </Stack>
        ) : effectiveReadOnly ? (
          <Alert severity="info" variant="outlined">
            {t("chat.readOnlyNotice")}
          </Alert>
        ) : (
          <Box component="form" noValidate onSubmit={handleFormSubmit}>
            {sendError ? (
              <Alert severity="error" sx={{ mb: 1.5 }}>
                {sendError}
              </Alert>
            ) : null}
            <Stack direction="row" spacing={1} alignItems="flex-end">
              <TextField
                fullWidth
                multiline
                maxRows={4}
                size="small"
                placeholder={t("chat.placeholder")}
                aria-label={t("chat.placeholder")}
                value={draft}
                onChange={(e) => setDraft(e.target.value)}
                onKeyDown={handleKeyDown}
                inputProps={{ maxLength: MAX_MESSAGE_LENGTH }}
                disabled={sending}
              />
              <Button
                type="submit"
                variant="contained"
                disabled={sending || !draft.trim()}
                endIcon={sending ? <CircularProgress size={16} color="inherit" /> : <SendIcon />}
                sx={{ flexShrink: 0, height: 40 }}
              >
                {t("chat.send")}
              </Button>
            </Stack>
            <Typography
              variant="caption"
              color="text.secondary"
              display="block"
              textAlign="right"
              sx={{ mt: 0.5 }}
            >
              {draft.length} / {MAX_MESSAGE_LENGTH}
            </Typography>
          </Box>
        )}
      </Box>
      <BlockUserDialog
        open={blockDialogOpen}
        targetUserId={resolvedCounterpartId}
        targetUserName={counterpartName}
        jwt={jwt}
        onClose={() => setBlockDialogOpen(false)}
        onBlocked={(blocked) => {
          setUserBlocked(true);
          setBlockUpcomingAcceptedWarning(Boolean(blocked?.hasUpcomingAcceptedRide));
        }}
      />
      <ReportDialog
        open={reportDialogOpen}
        targetUserId={resolvedCounterpartId}
        targetUserName={counterpartName}
        jwt={jwt}
        onClose={() => setReportDialogOpen(false)}
        onSubmitted={() => setReportSuccess(true)}
      />
    </Drawer>
  );
};

export default RideChatDrawer;
