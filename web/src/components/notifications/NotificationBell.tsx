import CircleIcon from "@mui/icons-material/Circle";
import DoneAllIcon from "@mui/icons-material/DoneAllRounded";
import NotificationsIcon from "@mui/icons-material/NotificationsNoneRounded";
import StarIcon from "@mui/icons-material/StarRounded";
import {
  Alert,
  Badge,
  Box,
  Button,
  Chip,
  Divider,
  IconButton,
  List,
  ListItemButton,
  ListItemText,
  Popover,
  Skeleton,
  Stack,
  Tooltip,
  Typography,
} from "@mui/material";
import { alpha } from "@mui/material/styles";
import { MouseEvent, useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type { NotificationModel } from "../../api/types";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { NotificationService } from "../../services/NotificationService";
import { RealtimeService } from "../../services/RealtimeService";

const POLL_INTERVAL_MS = 30_000;

export interface NotificationBellProps {
  jwt: string;
}

function isSafeInternalPath(url?: string | null): url is string {
  return Boolean(url && url.startsWith("/") && !url.startsWith("//") && !url.startsWith("/\\"));
}

function getNotificationTargetUrl(notification: NotificationModel): string | null {
  if (notification.type === "ReviewReminder" && notification.relatedTransportId) {
    if (
      isSafeInternalPath(notification.linkUrl) &&
      notification.linkUrl.includes("reviewTransportId=")
    ) {
      return notification.linkUrl;
    }
    return `/my-schedule?reviewTransportId=${encodeURIComponent(notification.relatedTransportId)}`;
  }

  if (notification.type === "ChatMessageReceived" && notification.relatedTransportId) {
    if (isSafeInternalPath(notification.linkUrl)) {
      if (
        notification.linkUrl.includes("openChat=") ||
        notification.linkUrl.includes("transportId=")
      ) {
        return notification.linkUrl;
      }
      const separator = notification.linkUrl.includes("?") ? "&" : "?";
      return `${notification.linkUrl}${separator}openChat=${encodeURIComponent(notification.relatedTransportId)}`;
    }
    return `/messages?transportId=${encodeURIComponent(notification.relatedTransportId)}`;
  }

  return isSafeInternalPath(notification.linkUrl) ? notification.linkUrl : null;
}

const NotificationBell = ({ jwt }: NotificationBellProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const navigate = useNavigate();

  const [anchorEl, setAnchorEl] = useState<HTMLElement | null>(null);
  const [notificationState, setNotificationState] = useState<{
    items: NotificationModel[];
    unreadCount: number;
  }>({ items: [], unreadCount: 0 });
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [markingAll, setMarkingAll] = useState(false);
  const [realtimeConnected, setRealtimeConnected] = useState(
    () => RealtimeService.getStatus() === "connected"
  );
  const requestIdRef = useRef(0);
  const tokenRef = useRef(jwt);
  tokenRef.current = jwt;
  const hasToken = Boolean(jwt);
  const currentUserId = useMemo(() => getUserIdFromToken(jwt), [jwt]);

  const { items, unreadCount } = notificationState;
  const open = Boolean(anchorEl);

  const fetchNotifications = useCallback(
    async (silent = false) => {
      const token = tokenRef.current;
      if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) return;
      const reqId = ++requestIdRef.current;
      if (!silent) {
        setLoading(true);
        setLoadError(null);
      }

      const res = await NotificationService.getAll(token, 1, 30);
      if (reqId !== requestIdRef.current) return;

      if (res.ok && res.data) {
        setNotificationState({
          items: res.data.items ?? [],
          unreadCount: res.data.unreadCount ?? 0,
        });
        setLoadError(null);
      } else if (!silent) {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }

      setLoading(false);
    },
    [currentUserId, hasToken]
  );

  useEffect(() => {
    const token = tokenRef.current;
    if (!hasToken || !token) {
      setNotificationState({ items: [], unreadCount: 0 });
      setRealtimeConnected(false);
      return;
    }

    void fetchNotifications(true);

    const unsubStatus = RealtimeService.onStatusChange((status) => {
      setRealtimeConnected(status === "connected");
    });
    const unsubNotifications = RealtimeService.subscribeNotifications(token, (notification) => {
      setNotificationState((prev) => {
        if (notification.id && prev.items.some((item) => item.id === notification.id)) {
          return prev;
        }
        return {
          items: [notification, ...prev.items].slice(0, 30),
          unreadCount: notification.isRead ? prev.unreadCount : prev.unreadCount + 1,
        };
      });
    });
    const unsubReconnect = RealtimeService.onReconnected(() => {
      void fetchNotifications(true);
    });

    return () => {
      requestIdRef.current += 1;
      unsubStatus();
      unsubNotifications();
      unsubReconnect();
    };
  }, [currentUserId, fetchNotifications, hasToken]);

  useEffect(() => {
    if (!hasToken || realtimeConnected) {
      return;
    }

    const intervalId = window.setInterval(() => {
      if (document.visibilityState !== "hidden") {
        void fetchNotifications(true);
      }
    }, POLL_INTERVAL_MS);

    return () => {
      window.clearInterval(intervalId);
    };
  }, [fetchNotifications, hasToken, realtimeConnected]);

  const handleOpen = (event: MouseEvent<HTMLElement>) => {
    setAnchorEl(event.currentTarget);
    void fetchNotifications(items.length > 0);
  };

  const handleClose = () => {
    setAnchorEl(null);
  };

  const handleItemClick = async (notification: NotificationModel) => {
    const targetUrl = getNotificationTargetUrl(notification);
    handleClose();
    if (targetUrl) {
      navigate(targetUrl);
    }

    if (!notification.isRead && notification.id) {
      const id = notification.id;
      setNotificationState((prev) => ({
        items: prev.items.map((n) => (n.id === id ? { ...n, isRead: true } : n)),
        unreadCount: Math.max(0, prev.unreadCount - 1),
      }));
      const res = await NotificationService.markAsRead(id, jwt);
      if (!res.ok) {
        setNotificationState((prev) => ({
          items: prev.items.map((n) => (n.id === id ? { ...n, isRead: false } : n)),
          unreadCount: prev.unreadCount + 1,
        }));
      }
    }
  };

  const handleMarkAllRead = async () => {
    if (markingAll || unreadCount === 0) return;
    setMarkingAll(true);
    const res = await NotificationService.markAllAsRead(jwt);
    setMarkingAll(false);
    if (res.ok) {
      setNotificationState((prev) => ({
        items: prev.items.map((n) => ({ ...n, isRead: true })),
        unreadCount: 0,
      }));
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || t("notifications.loadFailed"));
    }
  };

  const pendingReviewNotifications = useMemo(
    () => items.filter((item) => item.type === "ReviewReminder" && !item.isRead),
    [items]
  );

  const ariaLabel =
    unreadCount > 0
      ? t("notifications.bellUnreadAria", { count: unreadCount })
      : t("notifications.bellAria");

  return (
    <>
      <Tooltip title={ariaLabel}>
        <IconButton
          type="button"
          size="small"
          aria-label={ariaLabel}
          aria-controls={open ? "notifications-popover" : undefined}
          aria-haspopup="true"
          aria-expanded={open}
          onClick={handleOpen}
          sx={{
            border: 1,
            borderColor: "divider",
            borderRadius: 2,
            color: "text.primary",
          }}
        >
          <Badge badgeContent={unreadCount} color="error" max={99}>
            <NotificationsIcon fontSize="small" />
          </Badge>
        </IconButton>
      </Tooltip>

      <Popover
        id="notifications-popover"
        open={open}
        anchorEl={anchorEl}
        onClose={handleClose}
        anchorOrigin={{ vertical: "bottom", horizontal: "right" }}
        transformOrigin={{ vertical: "top", horizontal: "right" }}
        PaperProps={{
          sx: {
            mt: 1,
            width: { xs: 320, sm: 380 },
            maxHeight: 440,
            display: "flex",
            flexDirection: "column",
            borderRadius: 2.5,
          },
        }}
      >
        <Stack
          direction="row"
          alignItems="center"
          justifyContent="space-between"
          sx={{ px: 2, py: 1.5 }}
        >
          <Typography variant="subtitle1" fontWeight={700}>
            {t("notifications.title")}
          </Typography>
          {unreadCount > 0 ? (
            <Button
              size="small"
              startIcon={<DoneAllIcon fontSize="small" />}
              disabled={markingAll}
              onClick={() => void handleMarkAllRead()}
            >
              {t("notifications.markAllRead")}
            </Button>
          ) : null}
        </Stack>

        <Divider />

        {!loading && loadError === null && pendingReviewNotifications.length > 0 ? (
          <Box
            sx={{
              px: 2,
              py: 1,
              bgcolor: (theme) => alpha(theme.palette.warning.main, 0.12),
              borderBottom: 1,
              borderColor: "divider",
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              gap: 1,
            }}
          >
            <Stack direction="row" spacing={0.75} alignItems="center">
              <StarIcon fontSize="small" color="warning" />
              <Typography variant="caption" fontWeight={700}>
                {t("notifications.pendingReviewsSummary", {
                  count: pendingReviewNotifications.length,
                })}
              </Typography>
            </Stack>
            <Button
              size="small"
              color="warning"
              variant="contained"
              onClick={() => void handleItemClick(pendingReviewNotifications[0])}
            >
              {t("reviews.rateRide")}
            </Button>
          </Box>
        ) : null}

        <Box sx={{ overflowY: "auto", flexGrow: 1 }}>
          {loading ? (
            <Stack spacing={1} sx={{ p: 2 }}>
              <Skeleton variant="rounded" height={52} />
              <Skeleton variant="rounded" height={52} />
            </Stack>
          ) : loadError !== null ? (
            <Box sx={{ p: 2 }}>
              <Alert
                severity="error"
                action={
                  <Button
                    color="inherit"
                    size="small"
                    onClick={() => void fetchNotifications(false)}
                  >
                    {t("common.retry")}
                  </Button>
                }
              >
                {loadError || t("notifications.loadFailed")}
              </Alert>
            </Box>
          ) : items.length === 0 ? (
            <Box sx={{ p: 3, textAlign: "center" }}>
              <Typography variant="body2" color="text.secondary">
                {t("notifications.emptyState")}
              </Typography>
            </Box>
          ) : (
            <List disablePadding>
              {items.map((item) => {
                const isReviewReminder = item.type === "ReviewReminder";
                return (
                  <ListItemButton
                    key={item.id}
                    alignItems="flex-start"
                    onClick={() => void handleItemClick(item)}
                    sx={{
                      px: 2,
                      py: 1.25,
                      bgcolor: isReviewReminder
                        ? (theme) => alpha(theme.palette.warning.main, item.isRead ? 0.04 : 0.12)
                        : item.isRead
                          ? "transparent"
                          : "action.hover",
                      borderLeft: isReviewReminder ? 3 : 0,
                      borderLeftColor: isReviewReminder ? "warning.main" : undefined,
                      borderBottom: 1,
                      borderColor: "divider",
                    }}
                  >
                    <Box sx={{ pt: 0.5, mr: 1.25, width: 16, flexShrink: 0 }}>
                      {isReviewReminder ? (
                        <StarIcon sx={{ fontSize: 16, color: "warning.main", display: "block" }} />
                      ) : !item.isRead ? (
                        <CircleIcon
                          sx={{ fontSize: 8, color: "primary.main", display: "block", mt: 0.25 }}
                        />
                      ) : null}
                    </Box>
                    <ListItemText
                      primaryTypographyProps={{ component: "div" }}
                      primary={
                        <Stack
                          direction="row"
                          alignItems="center"
                          justifyContent="space-between"
                          spacing={1}
                        >
                          <Typography variant="body2" fontWeight={item.isRead ? 500 : 700}>
                            {item.title}
                          </Typography>
                          {isReviewReminder ? (
                            <Chip
                              size="small"
                              color="warning"
                              variant="outlined"
                              label={t("reviews.rateRide")}
                              sx={{ height: 20, fontSize: "0.7rem", flexShrink: 0 }}
                            />
                          ) : null}
                        </Stack>
                      }
                      secondary={
                        <>
                          <Typography
                            variant="body2"
                            color="text.secondary"
                            component="span"
                            display="block"
                            sx={{ mt: 0.25 }}
                          >
                            {item.body}
                          </Typography>
                          {item.createdAt ? (
                            <Typography
                              variant="caption"
                              color="text.secondary"
                              component="span"
                              display="block"
                              sx={{ mt: 0.5 }}
                            >
                              {ToTextHelper.dateToText(item.createdAt, lang)}
                            </Typography>
                          ) : null}
                        </>
                      }
                    />
                  </ListItemButton>
                );
              })}
            </List>
          )}
        </Box>
      </Popover>
    </>
  );
};

export default NotificationBell;
