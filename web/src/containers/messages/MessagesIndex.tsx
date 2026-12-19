import ChatBubbleOutlineIcon from "@mui/icons-material/ChatBubbleOutline";
import RefreshIcon from "@mui/icons-material/Refresh";
import {
  Alert,
  Badge,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  CircularProgress,
  Container,
  Divider,
  IconButton,
  Link,
  List,
  ListItemButton,
  Paper,
  Skeleton,
  Stack,
  Tooltip,
  Typography,
  useMediaQuery,
} from "@mui/material";
import { alpha, useTheme } from "@mui/material/styles";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useSearchParams } from "react-router-dom";
import type { ChatMessageModel, ConversationSummaryModel } from "../../api/types";
import { getMatchStatusBadge } from "../../components/ads/MatchCard";
import RideChatPanel from "../../components/chat/RideChatPanel";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { RealtimeService } from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";

const PAGE_SIZE = 20;

function getListingPath(item: ConversationSummaryModel): string {
  return item.targetAdType === "Need"
    ? `/transportneeds/${item.targetAdId}`
    : `/transportoffers/${item.targetAdId}`;
}

function buildPreview(content: string): string {
  const normalized = content.trim();
  return normalized.length <= 120 ? normalized : `${normalized.slice(0, 117)}...`;
}

const MessagesIndex = () => {
  const { t, i18n } = useTranslation();
  const theme = useTheme();
  const isDesktop = useMediaQuery(theme.breakpoints.up("md"));
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();

  const jwt = auth.token ?? "";
  const tokenRef = useRef(jwt);
  tokenRef.current = jwt;
  const hasToken = Boolean(jwt);
  const currentUserId = useMemo(() => getUserIdFromToken(jwt), [jwt]);
  const urlTransportId = searchParams.get("transportId");

  const [conversations, setConversations] = useState<ConversationSummaryModel[]>([]);
  const [totalUnreadCount, setTotalUnreadCount] = useState(0);
  const [page, setPage] = useState(1);
  const [hasMore, setHasMore] = useState(false);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [loadMoreError, setLoadMoreError] = useState<string | null>(null);
  const [selectedTransportId, setSelectedTransportId] = useState<string | null>(
    () => urlTransportId
  );

  const controllerRef = useRef<AbortController | null>(null);
  const loadMoreControllerRef = useRef<AbortController | null>(null);
  const requestIdRef = useRef(0);
  const pendingNonSilentLoadRef = useRef(false);
  const selectedTransportIdRef = useRef(selectedTransportId);
  selectedTransportIdRef.current = selectedTransportId;

  useEffect(() => {
    if (urlTransportId) {
      setSelectedTransportId(urlTransportId);
    }
  }, [urlTransportId]);

  const selectConversation = useCallback(
    (transportId: string | null) => {
      setSelectedTransportId(transportId);
      const nextParams = new URLSearchParams(searchParams);
      if (transportId) {
        nextParams.set("transportId", transportId);
      } else {
        nextParams.delete("transportId");
      }
      setSearchParams(nextParams, { replace: true });
    },
    [searchParams, setSearchParams]
  );

  const loadConversations = useCallback(
    async (options?: { silent?: boolean; nextPage?: number; append?: boolean }) => {
      const token = tokenRef.current;
      if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
        if (!hasToken || !token) {
          pendingNonSilentLoadRef.current = false;
          setLoading(false);
          setLoadingMore(false);
        }
        return;
      }

      const targetPage = options?.nextPage ?? 1;
      const append = Boolean(options?.append);

      const controller = new AbortController();
      if (append) {
        loadMoreControllerRef.current?.abort();
        loadMoreControllerRef.current = controller;
      } else {
        controllerRef.current?.abort();
        loadMoreControllerRef.current?.abort();
        loadMoreControllerRef.current = null;
        controllerRef.current = controller;
        setLoadingMore(false);
        setLoadMoreError(null);
      }

      const reqId = ++requestIdRef.current;
      if (append) {
        setLoadingMore(true);
        setLoadMoreError(null);
      } else if (!options?.silent) {
        pendingNonSilentLoadRef.current = true;
        setLoading(true);
        setLoadError(null);
      }

      const res = await TransportService.getConversations(
        token,
        targetPage,
        PAGE_SIZE,
        controller.signal
      );

      if (append) {
        if (loadMoreControllerRef.current === controller) {
          loadMoreControllerRef.current = null;
        }
      } else if (controllerRef.current === controller) {
        controllerRef.current = null;
      }

      if (controller.signal.aborted || res.aborted || reqId !== requestIdRef.current) {
        return;
      }

      const hadPendingNonSilentLoad = !append && pendingNonSilentLoadRef.current;
      if (!append) {
        pendingNonSilentLoadRef.current = false;
      }

      if (res.ok && res.data) {
        const fetchedItems = res.data.items ?? [];
        setConversations((prev) => {
          if (!append) {
            return fetchedItems;
          }
          const existingIds = new Set(prev.map((c) => c.transportId));
          const uniqueNew = fetchedItems.filter((c) => !existingIds.has(c.transportId));
          return [...prev, ...uniqueNew];
        });
        setTotalUnreadCount(res.data.totalUnreadCount ?? 0);
        setPage(res.data.page ?? targetPage);
        setHasMore(Boolean(res.data.hasMore));
        if (append) {
          setLoadMoreError(null);
        } else {
          setLoadError(null);
        }
      } else if (append) {
        setLoadMoreError(res.messages?.filter(Boolean).join(" ") || "");
      } else if (!options?.silent || hadPendingNonSilentLoad) {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }

      if (append) {
        setLoadingMore(false);
      } else {
        setLoading(false);
      }
    },
    [currentUserId, hasToken]
  );

  useEffect(() => {
    void loadConversations();
    return () => {
      requestIdRef.current += 1;
      pendingNonSilentLoadRef.current = false;
      controllerRef.current?.abort();
      loadMoreControllerRef.current?.abort();
      controllerRef.current = null;
      loadMoreControllerRef.current = null;
    };
  }, [loadConversations, connectivityRetryTick]);

  useEffect(() => {
    const token = tokenRef.current;
    if (!hasToken || !token) return;

    const unsubNotifs = RealtimeService.subscribeNotifications(token, (notification) => {
      if (notification.type === "ChatMessageReceived") {
        void loadConversations({ silent: true });
      }
    });
    const unsubMatchStatus = RealtimeService.subscribeMatchStatusChanged(token, () => {
      void loadConversations({ silent: true });
    });
    const unsubReconnect = RealtimeService.onReconnected(() => {
      void loadConversations({ silent: true });
    });

    return () => {
      unsubNotifs();
      unsubMatchStatus();
      unsubReconnect();
    };
  }, [currentUserId, hasToken, loadConversations]);

  useEffect(() => {
    if (isDesktop && !selectedTransportId && !loading && conversations.length > 0) {
      setSelectedTransportId(conversations[0].transportId);
    }
  }, [conversations, isDesktop, loading, selectedTransportId]);

  const selectedConversation = useMemo(
    () => conversations.find((c) => c.transportId === selectedTransportId) ?? null,
    [conversations, selectedTransportId]
  );

  const handleMessagesRead = useCallback((transportId: string) => {
    setConversations((prev) => {
      let clearedCount = 0;
      const updated = prev.map((conv) => {
        if (conv.transportId === transportId && (conv.unreadCount ?? 0) > 0) {
          clearedCount = conv.unreadCount ?? 0;
          return { ...conv, unreadCount: 0 };
        }
        return conv;
      });
      if (clearedCount > 0) {
        setTotalUnreadCount((prevTotal) => Math.max(0, prevTotal - clearedCount));
      }
      return updated;
    });
  }, []);

  const handleMessageSent = useCallback((message: ChatMessageModel) => {
    setConversations((prev) => {
      const targetIndex = prev.findIndex((c) => c.transportId === message.transportId);
      if (targetIndex < 0) {
        return prev;
      }
      const existing = prev[targetIndex];
      const updated: ConversationSummaryModel = {
        ...existing,
        lastMessagePreview: buildPreview(message.content),
        lastMessageAt: message.createdAt,
        lastMessageSenderId: message.senderId,
        lastActivityAt: message.createdAt,
      };
      return [updated, ...prev.slice(0, targetIndex), ...prev.slice(targetIndex + 1)];
    });
  }, []);

  const showingDetailOnMobile = Boolean(selectedTransportId);

  return (
    <Container maxWidth="lg" sx={{ my: 4 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={1.5}
        sx={{ mb: 3 }}
      >
        <Box>
          <Stack direction="row" spacing={1.25} alignItems="center">
            <Typography variant="h4" component="h1">
              {t("messages.title")}
            </Typography>
            {totalUnreadCount > 0 ? (
              <Chip
                size="small"
                color="error"
                label={t("messages.unreadTotal", { count: totalUnreadCount })}
              />
            ) : null}
          </Stack>
          <Typography variant="body2" color="text.secondary">
            {t("messages.subtitle")}
          </Typography>
        </Box>
        <Tooltip title={t("messages.refresh")}>
          <span>
            <IconButton
              aria-label={t("messages.refresh")}
              onClick={() => void loadConversations()}
              disabled={loading}
              sx={{ border: 1, borderColor: "divider", borderRadius: 2 }}
            >
              <RefreshIcon fontSize="small" />
            </IconButton>
          </span>
        </Tooltip>
      </Stack>

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rounded" height={88} />
          <Skeleton variant="rounded" height={88} />
          <Skeleton variant="rounded" height={88} />
        </Stack>
      ) : loadError !== null ? (
        serverUnreachable ? null : (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void loadConversations()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("messages.loadFailed")}
          </Alert>
        )
      ) : conversations.length === 0 && !selectedTransportId ? (
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2} alignItems="flex-start">
              <Typography variant="body1" color="text.secondary">
                {t("messages.emptyState")}
              </Typography>
              <Stack direction="row" spacing={2}>
                <Button
                  component={RouterLink}
                  to="/transportoffers"
                  variant="contained"
                  size="small"
                >
                  {t("messages.browseOffers")}
                </Button>
                <Button component={RouterLink} to="/transportneeds" variant="outlined" size="small">
                  {t("messages.browseNeeds")}
                </Button>
              </Stack>
            </Stack>
          </CardContent>
        </Card>
      ) : (
        <Paper
          variant="outlined"
          sx={{
            display: "flex",
            flexDirection: { xs: "column", md: "row" },
            height: { xs: "auto", md: "calc(100vh - 230px)" },
            minHeight: { xs: 420, md: 540 },
            maxHeight: { md: 760 },
            overflow: "hidden",
            borderRadius: 2,
          }}
        >
          {/* Conversation List Pane */}
          <Box
            sx={{
              width: { xs: "100%", md: 360 },
              flexShrink: 0,
              borderRight: { md: 1 },
              borderColor: "divider",
              display: { xs: showingDetailOnMobile ? "none" : "flex", md: "flex" },
              flexDirection: "column",
              minHeight: 0,
            }}
          >
            <List
              disablePadding
              aria-label={t("messages.title")}
              sx={{ overflowY: "auto", flexGrow: 1 }}
            >
              {conversations.map((conv) => {
                const isSelected = conv.transportId === selectedTransportId;
                const isPassenger = conv.role === "Passenger";
                const statusBadge = getMatchStatusBadge(conv.matchStatus, t);
                const unread = conv.unreadCount ?? 0;
                const previewText = conv.lastMessagePreview
                  ? conv.lastMessageSenderId && currentUserId === conv.lastMessageSenderId
                    ? t("messages.youPrefix", { preview: conv.lastMessagePreview })
                    : conv.lastMessagePreview
                  : t("messages.noMessagesYet");

                return (
                  <ListItemButton
                    key={conv.transportId}
                    selected={isSelected}
                    onClick={() => selectConversation(conv.transportId)}
                    alignItems="flex-start"
                    sx={{
                      px: 2,
                      py: 1.5,
                      borderBottom: 1,
                      borderColor: "divider",
                      bgcolor: isSelected
                        ? alpha(theme.palette.primary.main, 0.1)
                        : unread > 0
                          ? alpha(theme.palette.primary.main, 0.04)
                          : undefined,
                    }}
                  >
                    <Box sx={{ width: "100%", minWidth: 0 }}>
                      <Stack
                        direction="row"
                        justifyContent="space-between"
                        alignItems="center"
                        spacing={1}
                        sx={{ mb: 0.5 }}
                      >
                        <Typography
                          variant="subtitle2"
                          fontWeight={unread > 0 ? 700 : 600}
                          noWrap
                          sx={{ minWidth: 0 }}
                        >
                          {conv.counterpartName || t("common.user")}
                        </Typography>
                        <Stack direction="row" spacing={1} alignItems="center" flexShrink={0}>
                          {conv.lastActivityAt ? (
                            <Typography variant="caption" color="text.secondary">
                              {ToTextHelper.dateToText(conv.lastActivityAt, lang)}
                            </Typography>
                          ) : null}
                          {unread > 0 ? (
                            <Badge
                              badgeContent={unread}
                              color="error"
                              max={99}
                              sx={{
                                "& .MuiBadge-badge": { position: "static", transform: "none" },
                              }}
                            />
                          ) : null}
                        </Stack>
                      </Stack>

                      <Typography variant="body2" fontWeight={500} noWrap sx={{ mb: 0.5 }}>
                        {conv.originCity} &rarr; {conv.destinationCity}
                        {conv.startAt ? ` · ${ToTextHelper.dateToText(conv.startAt, lang)}` : ""}
                      </Typography>

                      <Stack
                        direction="row"
                        spacing={0.75}
                        alignItems="center"
                        sx={{ mb: 0.5 }}
                        flexWrap="wrap"
                        useFlexGap
                      >
                        <Chip
                          size="small"
                          label={
                            isPassenger ? t("schedule.rolePassenger") : t("schedule.roleDriver")
                          }
                          sx={{
                            height: 20,
                            fontSize: "0.7rem",
                            bgcolor: isPassenger ? "primary.main" : "info.main",
                            color: isPassenger ? "primary.contrastText" : "info.contrastText",
                          }}
                        />
                        <Chip
                          size="small"
                          label={statusBadge.label}
                          color={statusBadge.color}
                          sx={{ height: 20, fontSize: "0.7rem" }}
                        />
                      </Stack>

                      <Typography
                        variant="body2"
                        color={unread > 0 ? "text.primary" : "text.secondary"}
                        fontWeight={unread > 0 ? 600 : 400}
                        noWrap
                      >
                        {previewText}
                      </Typography>
                    </Box>
                  </ListItemButton>
                );
              })}
            </List>
            {hasMore ? (
              <>
                <Divider />
                <Box sx={{ p: 1.5, textAlign: "center" }}>
                  {loadMoreError !== null && !serverUnreachable ? (
                    <Alert
                      severity="error"
                      sx={{ textAlign: "left" }}
                      action={
                        <Button
                          color="inherit"
                          size="small"
                          disabled={loadingMore}
                          onClick={() =>
                            void loadConversations({ nextPage: page + 1, append: true })
                          }
                        >
                          {t("common.retry")}
                        </Button>
                      }
                    >
                      {loadMoreError || t("messages.loadFailed")}
                    </Alert>
                  ) : (
                    <Button
                      size="small"
                      variant="outlined"
                      disabled={loadingMore}
                      startIcon={loadingMore ? <CircularProgress size={14} /> : null}
                      onClick={() => void loadConversations({ nextPage: page + 1, append: true })}
                    >
                      {t("common.loadMore")}
                    </Button>
                  )}
                </Box>
              </>
            ) : null}
          </Box>

          {/* Active Conversation Thread Pane */}
          <Box
            sx={{
              flexGrow: 1,
              minWidth: 0,
              minHeight: { xs: 480, md: 0 },
              display: { xs: showingDetailOnMobile ? "flex" : "none", md: "flex" },
              flexDirection: "column",
            }}
          >
            {selectedTransportId ? (
              <RideChatPanel
                active
                transportId={selectedTransportId}
                counterpartUserId={selectedConversation?.counterpartUserId}
                counterpartName={selectedConversation?.counterpartName}
                subtitle={
                  selectedConversation
                    ? `${selectedConversation.originCity} → ${selectedConversation.destinationCity}${
                        selectedConversation.startAt
                          ? ` · ${ToTextHelper.dateToText(selectedConversation.startAt, lang)}`
                          : ""
                      }`
                    : null
                }
                headerExtra={
                  selectedConversation ? (
                    <Stack direction="row" spacing={1} alignItems="center" sx={{ mt: 0.5 }}>
                      <Chip
                        size="small"
                        label={getMatchStatusBadge(selectedConversation.matchStatus, t).label}
                        color={getMatchStatusBadge(selectedConversation.matchStatus, t).color}
                        sx={{ height: 20, fontSize: "0.7rem" }}
                      />
                      <Link
                        component={RouterLink}
                        to={getListingPath(selectedConversation)}
                        variant="caption"
                        underline="hover"
                      >
                        {t("messages.viewListing")}
                      </Link>
                    </Stack>
                  ) : null
                }
                showCounterpartLink
                readOnly={Boolean(selectedConversation?.isReadOnly)}
                blocked={Boolean(selectedConversation?.isBlocked)}
                jwt={jwt}
                onBack={() => selectConversation(null)}
                onMessagesRead={handleMessagesRead}
                onMessageSent={handleMessageSent}
              />
            ) : (
              <Box
                sx={{
                  m: "auto",
                  p: 4,
                  textAlign: "center",
                  color: "text.secondary",
                }}
              >
                <ChatBubbleOutlineIcon sx={{ fontSize: 40, mb: 1, opacity: 0.5 }} />
                <Typography variant="body1">{t("messages.selectPrompt")}</Typography>
              </Box>
            )}
          </Box>
        </Paper>
      )}
    </Container>
  );
};

export default MessagesIndex;
