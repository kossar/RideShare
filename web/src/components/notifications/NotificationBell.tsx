import {
  Circle as CircleIcon,
  DoneAllRounded as DoneAllIcon,
  NotificationsNoneRounded as NotificationsIcon,
} from "@mui/icons-material";
import {
  Alert,
  Badge,
  Box,
  Button,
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
import { MouseEvent, useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type { NotificationModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { NotificationService } from "../../services/NotificationService";

const POLL_INTERVAL_MS = 30_000;

export interface NotificationBellProps {
  jwt: string;
}

function isSafeInternalPath(url?: string | null): url is string {
  return Boolean(url && url.startsWith("/") && !url.startsWith("//") && !url.startsWith("/\\"));
}

const NotificationBell = ({ jwt }: NotificationBellProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const navigate = useNavigate();

  const [anchorEl, setAnchorEl] = useState<HTMLElement | null>(null);
  const [items, setItems] = useState<NotificationModel[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [loading, setLoading] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [markingAll, setMarkingAll] = useState(false);
  const requestIdRef = useRef(0);

  const open = Boolean(anchorEl);

  const fetchNotifications = useCallback(
    async (silent = false) => {
      if (!jwt) return;
      const reqId = ++requestIdRef.current;
      if (!silent) {
        setLoading(true);
        setLoadError(null);
      }

      const res = await NotificationService.getAll(jwt, 30);
      if (reqId !== requestIdRef.current) return;

      if (res.ok && res.data) {
        setItems(res.data.items ?? []);
        setUnreadCount(res.data.unreadCount ?? 0);
        setLoadError(null);
      } else if (!silent) {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }

      setLoading(false);
    },
    [jwt]
  );

  useEffect(() => {
    if (!jwt) {
      setItems([]);
      setUnreadCount(0);
      return;
    }

    void fetchNotifications(true);

    const intervalId = window.setInterval(() => {
      if (document.visibilityState !== "hidden") {
        void fetchNotifications(true);
      }
    }, POLL_INTERVAL_MS);

    return () => {
      requestIdRef.current += 1;
      window.clearInterval(intervalId);
    };
  }, [fetchNotifications, jwt]);

  const handleOpen = (event: MouseEvent<HTMLElement>) => {
    setAnchorEl(event.currentTarget);
    void fetchNotifications(items.length > 0);
  };

  const handleClose = () => {
    setAnchorEl(null);
  };

  const handleItemClick = async (notification: NotificationModel) => {
    const targetUrl = notification.linkUrl;
    handleClose();
    if (isSafeInternalPath(targetUrl)) {
      navigate(targetUrl);
    }

    if (!notification.isRead && notification.id) {
      const id = notification.id;
      setItems((prev) => prev.map((n) => (n.id === id ? { ...n, isRead: true } : n)));
      setUnreadCount((prev) => Math.max(0, prev - 1));
      const res = await NotificationService.markAsRead(id, jwt);
      if (!res.ok) {
        setItems((prev) => prev.map((n) => (n.id === id ? { ...n, isRead: false } : n)));
        setUnreadCount((prev) => prev + 1);
      }
    }
  };

  const handleMarkAllRead = async () => {
    if (markingAll || unreadCount === 0) return;
    setMarkingAll(true);
    const res = await NotificationService.markAllAsRead(jwt);
    setMarkingAll(false);
    if (res.ok) {
      setItems((prev) => prev.map((n) => ({ ...n, isRead: true })));
      setUnreadCount(0);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || t("notifications.loadFailed"));
    }
  };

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
              {items.map((item) => (
                <ListItemButton
                  key={item.id}
                  alignItems="flex-start"
                  onClick={() => void handleItemClick(item)}
                  sx={{
                    px: 2,
                    py: 1.25,
                    bgcolor: item.isRead ? "transparent" : "action.hover",
                    borderBottom: 1,
                    borderColor: "divider",
                  }}
                >
                  <Box sx={{ pt: 0.75, mr: 1.25, width: 10, flexShrink: 0 }}>
                    {!item.isRead ? (
                      <CircleIcon sx={{ fontSize: 8, color: "primary.main", display: "block" }} />
                    ) : null}
                  </Box>
                  <ListItemText
                    primary={
                      <Typography variant="body2" fontWeight={item.isRead ? 500 : 700}>
                        {item.title}
                      </Typography>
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
              ))}
            </List>
          )}
        </Box>
      </Popover>
    </>
  );
};

export default NotificationBell;
