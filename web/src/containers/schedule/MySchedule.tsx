import ChatIcon from "@mui/icons-material/ChatBubbleOutline";
import DirectionsCarIcon from "@mui/icons-material/DirectionsCarOutlined";
import MoreVertIcon from "@mui/icons-material/MoreVert";
import PhoneIcon from "@mui/icons-material/PhoneOutlined";
import ReplayIcon from "@mui/icons-material/Replay";
import ShareIcon from "@mui/icons-material/ShareOutlined";
import StarIcon from "@mui/icons-material/StarRounded";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import {
  Alert,
  Badge,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Container,
  FormControlLabel,
  IconButton,
  Link,
  ListItemText,
  Menu,
  MenuItem,
  Pagination,
  Paper,
  Skeleton,
  Stack,
  Switch,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tabs,
  ToggleButton,
  ToggleButtonGroup,
  Typography,
} from "@mui/material";
import { alpha } from "@mui/material/styles";
import {
  Fragment,
  lazy,
  Suspense,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
} from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useSearchParams } from "react-router-dom";
import type { ReviewModel, RideLocationUpdatedEvent, ScheduleItemModel } from "../../api/types";
import CancelMatchDialog from "../../components/ads/CancelMatchDialog";
import CloneRideDialog, { type CloneRideTarget } from "../../components/ads/CloneRideDialog";
import DisputeNoShowDialog from "../../components/ads/DisputeNoShowDialog";
import FrequentRoutesStrip from "../../components/ads/FrequentRoutesStrip";
import {
  DecisionDeadlineChip,
  getMatchStatusBadge,
  isMatchChatReadOnly,
} from "../../components/ads/MatchCard";
import PaymentMethodChips from "../../components/ads/PaymentMethodChips";
import RideCheckInControls, {
  applyRideCheckInEvent,
  type CheckInActionStatus,
} from "../../components/ads/RideCheckInControls";
import ReportNoShowDialog from "../../components/ads/ReportNoShowDialog";
import RideChatDrawer from "../../components/chat/RideChatDrawer";
import ReviewDialog from "../../components/reviews/ReviewDialog";
import AddToCalendarMenu from "../../components/trips/AddToCalendarMenu";
import TripShareDialog from "../../components/trips/TripShareDialog";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { formatMatchedStopLabel } from "../../helpers/multiStopHelpers";
import { formatScheduleVehicle, isRideInProgress } from "../../helpers/scheduleHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { isScheduleConflictError } from "../../services/BaseService";
import { RealtimeService } from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";

const LiveDriverMap = lazy(() => import("../../components/map/LiveDriverMap"));

const PAGE_SIZE = 50;
const LIVE_LOCATION_THROTTLE_MS = 10_000;

function applyRideLocationEvent(
  item: ScheduleItemModel,
  event: RideLocationUpdatedEvent
): ScheduleItemModel {
  if (item.transportOfferId !== event.transportOfferId || item.status !== "Accepted") {
    return item;
  }

  if (
    !event.isActive ||
    typeof event.latitude !== "number" ||
    typeof event.longitude !== "number" ||
    !event.updatedAtUtc ||
    !event.expiresAtUtc
  ) {
    return { ...item, liveLocation: null };
  }

  return {
    ...item,
    liveLocation: {
      latitude: event.latitude,
      longitude: event.longitude,
      heading: event.heading ?? null,
      updatedAtUtc: event.updatedAtUtc,
      expiresAtUtc: event.expiresAtUtc,
    },
  };
}

type ScheduleTab = "upcoming" | "needsAction" | "past" | "cancelledDeclined" | "needsReview";
type RoleFilter = "all" | "Driver" | "Passenger";

function getDetailPath(item: ScheduleItemModel): string {
  return item.targetAdType === "Need"
    ? `/transportneeds/${item.targetAdId}`
    : `/transportoffers/${item.targetAdId}`;
}

function resolveScheduleCloneSource(
  item: ScheduleItemModel
): { adId: string; adType: "Offer" | "Need" } | null {
  if (item.role === "Driver") {
    const adId = item.transportOfferId || (item.targetAdType === "Offer" ? item.targetAdId : null);
    return adId ? { adId, adType: "Offer" } : null;
  }
  const adId = item.transportNeedId || (item.targetAdType === "Need" ? item.targetAdId : null);
  return adId ? { adId, adType: "Need" } : null;
}

function isPastOrTerminalScheduleStatus(status?: string | null): boolean {
  return (
    status === "Completed" ||
    status === "Expired" ||
    status === "Cancelled" ||
    status === "Denied" ||
    status === "NoShow"
  );
}

function formatScheduleAddresses(item: ScheduleItemModel): string | null {
  const origin = item.originAddress?.trim();
  const dest = item.destinationAddress?.trim();
  if (origin && dest) {
    return `${origin} → ${dest}`;
  }
  return origin || dest || null;
}

const MySchedule = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();
  const searchParamsRef = useRef(searchParams);
  searchParamsRef.current = searchParams;
  const setSearchParamsRef = useRef(setSearchParams);
  setSearchParamsRef.current = setSearchParams;
  const rawPage = Number.parseInt(searchParams.get("page") ?? "1", 10);
  const page = Number.isFinite(rawPage) && rawPage > 0 ? rawPage : 1;
  const tabParam = searchParams.get("tab");
  const roleParam = searchParams.get("role");
  const reviewTransportId = searchParams.get("reviewTransportId");
  const activeTab: ScheduleTab =
    tabParam === "needsAction" ||
    tabParam === "past" ||
    tabParam === "cancelledDeclined" ||
    tabParam === "needsReview" ||
    tabParam === "upcoming"
      ? tabParam
      : reviewTransportId
        ? "needsReview"
        : "upcoming";
  const roleFilter: RoleFilter =
    roleParam === "Driver" || roleParam === "Passenger" ? roleParam : "all";

  const [items, setItems] = useState<ScheduleItemModel[]>([]);
  const [needsActionCount, setNeedsActionCount] = useState(0);
  const [totalPages, setTotalPages] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [chatTarget, setChatTarget] = useState<{
    transportId: string;
    counterpartUserId?: string | null;
    counterpartName?: string | null;
    subtitle: string;
    readOnly: boolean;
  } | null>(null);
  const [reviewTarget, setReviewTarget] = useState<{
    transportId: string;
    counterpartName?: string | null;
    routeLabel: string;
  } | null>(null);
  const [reviewSuccessState, setReviewSuccessState] = useState<"hidden" | "published" | null>(null);
  const [cancelTarget, setCancelTarget] = useState<{
    id: string;
    status?: string | null;
    startAt?: string | null;
  } | null>(null);
  const [cancelling, setCancelling] = useState(false);
  const [cancelSuccess, setCancelSuccess] = useState(false);
  const [cancelError, setCancelError] = useState<string | null>(null);
  const [completingId, setCompletingId] = useState<string | null>(null);
  const [checkingInId, setCheckingInId] = useState<string | null>(null);
  const [decidingId, setDecidingId] = useState<string | null>(null);
  const [noShowTargetId, setNoShowTargetId] = useState<string | null>(null);
  const [reportingNoShow, setReportingNoShow] = useState(false);
  const [disputeNoShowTargetId, setDisputeNoShowTargetId] = useState<string | null>(null);
  const [disputingNoShow, setDisputingNoShow] = useState(false);
  const [lifecycleSuccess, setLifecycleSuccess] = useState<string | null>(null);
  const [lifecycleError, setLifecycleError] = useState<string | null>(null);
  const [moreMenuState, setMoreMenuState] = useState<{
    anchorEl: HTMLElement;
    item: ScheduleItemModel;
  } | null>(null);
  const [shareTarget, setShareTarget] = useState<{
    transportId: string;
    routeLabel: string;
  } | null>(null);
  const [cloneTarget, setCloneTarget] = useState<CloneRideTarget | null>(null);
  const [sharingOfferIds, setSharingOfferIds] = useState<Set<string>>(() => new Set());
  const [togglingOfferId, setTogglingOfferId] = useState<string | null>(null);
  const watchIdsRef = useRef<Map<string, number>>(new Map());
  const watchTokensRef = useRef<Map<string, symbol>>(new Map());
  const lastSentAtRef = useRef<Map<string, number>>(new Map());
  const authTokenRef = useRef<string | null>(auth.token);
  authTokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = useMemo(() => getUserIdFromToken(auth.token), [auth.token]);

  const stopWatchingOffer = useCallback((offerId: string) => {
    watchTokensRef.current.delete(offerId);
    const watchId = watchIdsRef.current.get(offerId);
    if (watchId !== undefined && typeof navigator !== "undefined" && navigator.geolocation) {
      navigator.geolocation.clearWatch(watchId);
    }
    watchIdsRef.current.delete(offerId);
    lastSentAtRef.current.delete(offerId);
    setSharingOfferIds((prev) => {
      if (!prev.has(offerId)) return prev;
      const next = new Set(prev);
      next.delete(offerId);
      return next;
    });
  }, []);

  useEffect(() => {
    const watchMap = watchIdsRef.current;
    const tokenMap = watchTokensRef.current;
    const sentMap = lastSentAtRef.current;
    return () => {
      tokenMap.clear();
      if (typeof navigator !== "undefined" && navigator.geolocation) {
        for (const watchId of watchMap.values()) {
          navigator.geolocation.clearWatch(watchId);
        }
      }
      watchMap.clear();
      sentMap.clear();
    };
  }, []);

  const handleToggleLiveLocation = useCallback(
    async (offerId: string, currentlySharing: boolean) => {
      const token = authTokenRef.current;
      if (!token) return;

      setLifecycleSuccess(null);
      setLifecycleError(null);

      if (currentlySharing) {
        stopWatchingOffer(offerId);
        setTogglingOfferId(offerId);
        const res = await TransportService.stopLiveLocation(offerId, token);
        setTogglingOfferId(null);

        if (res.ok) {
          setItems((prev) =>
            prev.map((item) =>
              item.transportOfferId === offerId ? { ...item, liveLocation: null } : item
            )
          );
          setLifecycleSuccess(t("matching.liveLocation.shareStopped"));
        } else {
          setLifecycleError(
            res.messages?.filter(Boolean).join(" ") || t("matching.liveLocation.shareStopFailed")
          );
        }
        return;
      }

      if (typeof navigator === "undefined" || !navigator.geolocation) {
        setLifecycleError(t("matching.liveLocation.geolocationUnsupported"));
        return;
      }

      stopWatchingOffer(offerId);
      const watchToken = Symbol(offerId);
      watchTokensRef.current.set(offerId, watchToken);
      setSharingOfferIds((prev) => {
        const next = new Set(prev);
        next.add(offerId);
        return next;
      });

      const watchId = navigator.geolocation.watchPosition(
        (pos) => {
          const currentToken = authTokenRef.current;
          if (!currentToken || watchTokensRef.current.get(offerId) !== watchToken) {
            return;
          }

          const nowMs = Date.now();
          const lastSentMs = lastSentAtRef.current.get(offerId);
          if (lastSentMs !== undefined && nowMs - lastSentMs < LIVE_LOCATION_THROTTLE_MS) {
            return;
          }
          lastSentAtRef.current.set(offerId, nowMs);

          const rawHeading = pos.coords.heading;
          const heading =
            typeof rawHeading === "number" &&
            Number.isFinite(rawHeading) &&
            rawHeading >= 0 &&
            rawHeading <= 360
              ? rawHeading
              : null;

          void TransportService.updateLiveLocation(
            offerId,
            {
              latitude: pos.coords.latitude,
              longitude: pos.coords.longitude,
              heading,
            },
            currentToken
          ).then((res) => {
            if (watchTokensRef.current.get(offerId) !== watchToken) {
              return;
            }
            if (res.ok && res.data) {
              const updatedLoc = res.data;
              setItems((prev) =>
                prev.map((item) =>
                  item.transportOfferId === offerId && item.status === "Accepted"
                    ? { ...item, liveLocation: updatedLoc }
                    : item
                )
              );
            } else {
              stopWatchingOffer(offerId);
              setLifecycleError(
                res.messages?.filter(Boolean).join(" ") ||
                  t("matching.liveLocation.shareStartFailed")
              );
            }
          });
        },
        (err) => {
          if (watchTokensRef.current.get(offerId) !== watchToken) {
            return;
          }
          stopWatchingOffer(offerId);
          setLifecycleError(
            err.code === 1
              ? t("matching.liveLocation.geolocationPermissionDenied")
              : t("matching.liveLocation.geolocationUnavailable")
          );
        },
        { enableHighAccuracy: true, maximumAge: 5000, timeout: 15000 }
      );

      if (watchTokensRef.current.get(offerId) === watchToken) {
        watchIdsRef.current.set(offerId, watchId);
      } else {
        navigator.geolocation.clearWatch(watchId);
      }
    },
    [stopWatchingOffer, t]
  );

  const handleChatRead = useCallback((transportId: string) => {
    setItems((prev) =>
      prev.map((item) => (item.id === transportId ? { ...item, unreadMessageCount: 0 } : item))
    );
  }, []);

  const handleReviewSubmitted = useCallback((transportId: string, review?: ReviewModel) => {
    setItems((prev) =>
      prev.map((item) =>
        item.id === transportId ? { ...item, canReview: false, hasReviewed: true } : item
      )
    );
    setReviewSuccessState(review?.isPublished ? "published" : "hidden");
  }, []);

  const canCancelScheduleItem = (item: ScheduleItemModel): boolean =>
    Boolean(
      item.id &&
      (item.status === "Submitted" || item.status === "Accepted") &&
      (!item.startAt || new Date(item.startAt).getTime() > Date.now())
    );

  const handleConfirmCancel = async (reason?: string) => {
    if (!cancelTarget || !auth.token) return;
    setCancelling(true);
    setCancelError(null);
    setCancelSuccess(false);
    const res = reason
      ? await TransportService.cancel(cancelTarget.id, auth.token, reason)
      : await TransportService.cancel(cancelTarget.id, auth.token);
    setCancelling(false);
    setCancelTarget(null);

    if (res.ok) {
      setCancelSuccess(true);
      await Promise.all([loadSchedule(), loadNeedsActionCount()]);
    } else {
      setCancelError(res.messages?.filter(Boolean).join(" ") || t("matching.cancelFailed"));
    }
  };

  const scheduleStatusInfo = (
    status?: string | null
  ): {
    label: string;
    color: "default" | "info" | "success" | "warning" | "error";
  } => {
    if (status === "Open") {
      return { label: t("common.status.open"), color: "default" };
    }
    return getMatchStatusBadge(status, t);
  };

  const handleConfirmComplete = async (transportId: string) => {
    if (!auth.token) return;
    setCompletingId(transportId);
    setLifecycleSuccess(null);
    setLifecycleError(null);
    const res = await TransportService.complete(transportId, auth.token);
    setCompletingId(null);

    if (res.ok) {
      setLifecycleSuccess(t("matching.completeSuccess"));
      await loadSchedule();
    } else {
      setLifecycleError(res.messages?.filter(Boolean).join(" ") || t("matching.completeFailed"));
    }
  };

  const handleCheckIn = async (
    transportId: string,
    status: CheckInActionStatus,
    delayMinutes?: number | null
  ) => {
    if (!auth.token) return;
    setCheckingInId(transportId);
    setLifecycleSuccess(null);
    setLifecycleError(null);
    const res = await TransportService.checkIn(
      transportId,
      { status, delayMinutes: delayMinutes ?? null },
      auth.token
    );
    setCheckingInId(null);

    if (res.ok && res.data) {
      const updated = res.data;
      setItems((prev) =>
        prev.map((item) =>
          item.id === transportId
            ? {
                ...item,
                canConfirmAttendance: updated.canConfirmAttendance,
                canCheckIn: updated.canCheckIn,
                driverCheckIn: updated.driverCheckIn ?? item.driverCheckIn,
                passengerCheckIn: updated.passengerCheckIn ?? item.passengerCheckIn,
              }
            : item
        )
      );
      setLifecycleSuccess(t("matching.checkIn.updateSuccess"));
    } else {
      setLifecycleError(
        res.messages?.filter(Boolean).join(" ") || t("matching.checkIn.updateFailed")
      );
    }
  };

  const handleDecision = async (transportId: string, action: "accept" | "decline") => {
    if (!auth.token) return;
    setDecidingId(transportId);
    setLifecycleSuccess(null);
    setLifecycleError(null);
    const res =
      action === "accept"
        ? await TransportService.accept(transportId, auth.token)
        : await TransportService.decline(transportId, auth.token);
    setDecidingId(null);

    if (res.ok) {
      setLifecycleSuccess(
        action === "accept" ? t("matching.bookingAccepted") : t("matching.bookingDeclined")
      );
      await Promise.all([loadSchedule(), loadNeedsActionCount()]);
    } else if (isScheduleConflictError(res)) {
      setLifecycleError(t("matching.scheduleConflictError"));
    } else {
      setLifecycleError(res.messages?.filter(Boolean).join(" ") || t("matching.actionFailed"));
    }
  };

  const handleConfirmNoShow = async (reason?: string) => {
    if (!noShowTargetId || !auth.token) return;
    setReportingNoShow(true);
    setLifecycleSuccess(null);
    setLifecycleError(null);
    const res = reason
      ? await TransportService.reportNoShow(noShowTargetId, auth.token, reason)
      : await TransportService.reportNoShow(noShowTargetId, auth.token);
    setReportingNoShow(false);
    setNoShowTargetId(null);

    if (res.ok) {
      setLifecycleSuccess(t("matching.noShowSuccess"));
      await loadSchedule();
    } else {
      setLifecycleError(res.messages?.filter(Boolean).join(" ") || t("matching.noShowFailed"));
    }
  };

  const handleConfirmDisputeNoShow = async (reason: string) => {
    if (!disputeNoShowTargetId || !auth.token) return;
    setDisputingNoShow(true);
    setLifecycleSuccess(null);
    setLifecycleError(null);
    const res = await TransportService.disputeNoShow(disputeNoShowTargetId, auth.token, reason);
    setDisputingNoShow(false);
    setDisputeNoShowTargetId(null);

    if (res.ok) {
      setLifecycleSuccess(t("matching.disputeNoShowSuccess"));
      await loadSchedule();
    } else {
      setLifecycleError(
        res.messages?.filter(Boolean).join(" ") || t("matching.disputeNoShowFailed")
      );
    }
  };

  const scheduleControllerRef = useRef<AbortController | null>(null);
  const countControllerRef = useRef<AbortController | null>(null);

  const loadNeedsActionCount = useCallback(async () => {
    const token = authTokenRef.current;
    if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
      if (!hasToken || !token) {
        setNeedsActionCount(0);
      }
      return;
    }
    countControllerRef.current?.abort();
    const controller = new AbortController();
    countControllerRef.current = controller;

    const roleArg = roleFilter !== "all" ? roleFilter : undefined;
    const countResult = await TransportService.getScheduleNeedsActionCount(
      token,
      roleArg,
      controller.signal
    );
    if (controller.signal.aborted || countResult.aborted) {
      return;
    }
    if (countResult.ok && countResult.data) {
      setNeedsActionCount(countResult.data.count);
    }
  }, [currentUserId, hasToken, roleFilter]);

  const loadSchedule = useCallback(async () => {
    const token = authTokenRef.current;
    if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
      if (!hasToken || !token) {
        setLoading(false);
      }
      return;
    }
    scheduleControllerRef.current?.abort();
    const controller = new AbortController();
    scheduleControllerRef.current = controller;

    setLoading(true);
    setLoadError(null);
    const roleOpt = roleFilter !== "all" ? { role: roleFilter } : {};
    const queryConfig =
      activeTab === "past"
        ? { includePast: true, options: { timeframe: "past" as const, ...roleOpt } }
        : activeTab === "needsAction"
          ? {
              includePast: false,
              options: { timeframe: "upcoming" as const, needsAction: true, ...roleOpt },
            }
          : activeTab === "cancelledDeclined"
            ? {
                includePast: true,
                options: {
                  timeframe: "all" as const,
                  status: "CancelledOrDenied" as const,
                  ...roleOpt,
                },
              }
            : activeTab === "needsReview"
              ? {
                  includePast: true,
                  options: { timeframe: "past" as const, needsReview: true, ...roleOpt },
                }
              : { includePast: false, options: { timeframe: "upcoming" as const, ...roleOpt } };

    const result = await TransportService.getSchedulePaged(
      token,
      page,
      PAGE_SIZE,
      queryConfig.includePast,
      controller.signal,
      queryConfig.options
    );
    if (controller.signal.aborted || result.aborted) {
      return;
    }
    if (result.ok && result.data) {
      const nextTotalPages = Math.max(1, result.data.totalPages);
      if (result.data.totalPages > 0 && page > result.data.totalPages) {
        const nextParams = new URLSearchParams(searchParamsRef.current);
        if (result.data.totalPages <= 1) {
          nextParams.delete("page");
        } else {
          nextParams.set("page", String(result.data.totalPages));
        }
        setSearchParamsRef.current(nextParams, { replace: true });
        return;
      }
      setItems(result.data.items);
      if (activeTab === "needsAction") {
        setNeedsActionCount(result.data.totalCount);
      }
      setTotalPages(nextTotalPages);
      setTotalCount(result.data.totalCount);
    } else {
      setLoadError(result.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [activeTab, currentUserId, hasToken, page, roleFilter]);

  const loadScheduleRef = useRef(loadSchedule);
  loadScheduleRef.current = loadSchedule;
  const loadNeedsActionCountRef = useRef(loadNeedsActionCount);
  loadNeedsActionCountRef.current = loadNeedsActionCount;

  useEffect(() => {
    void loadSchedule();
    return () => {
      scheduleControllerRef.current?.abort();
    };
  }, [loadSchedule, connectivityRetryTick]);

  useEffect(() => {
    void loadNeedsActionCount();
    return () => {
      countControllerRef.current?.abort();
    };
  }, [loadNeedsActionCount, connectivityRetryTick]);

  useEffect(() => {
    const token = authTokenRef.current;
    if (!hasToken || !token) {
      return;
    }

    const unsubCheckIn = RealtimeService.subscribeRideCheckInUpdated(token, (event) => {
      setItems((prev) => prev.map((item) => applyRideCheckInEvent(item, event)));
    });

    const unsubLiveLocation = RealtimeService.subscribeRideLocationUpdated(token, (event) => {
      setItems((prev) => prev.map((item) => applyRideLocationEvent(item, event)));
    });

    const unsubMatchStatus = RealtimeService.subscribeMatchStatusChanged(token, (event) => {
      if (
        event.status === "Completed" ||
        event.status === "Cancelled" ||
        event.status === "NoShow" ||
        event.status === "Expired"
      ) {
        setItems((prev) => {
          const next = prev.map((item) =>
            item.id === event.transportId
              ? {
                  ...item,
                  status: event.status,
                  canConfirmAttendance: false,
                  canCheckIn: false,
                  canShareLiveLocation: false,
                  liveLocation: null,
                  canDecide: false,
                  decisionCutoffAtUtc: null,
                }
              : item
          );
          const stillAcceptedForOffer = next.some(
            (item) =>
              item.transportOfferId === event.transportOfferId &&
              item.status === "Accepted" &&
              item.canShareLiveLocation
          );
          if (!stillAcceptedForOffer && event.transportOfferId) {
            stopWatchingOffer(event.transportOfferId);
          }
          return next;
        });
      }
      void loadScheduleRef.current();
      void loadNeedsActionCountRef.current();
    });

    const unsubReconnect = RealtimeService.onReconnected(() => {
      void loadScheduleRef.current();
      void loadNeedsActionCountRef.current();
    });

    return () => {
      unsubCheckIn();
      unsubLiveLocation();
      unsubMatchStatus();
      unsubReconnect();
    };
  }, [currentUserId, hasToken, stopWatchingOffer]);

  useEffect(() => {
    if (loading || !reviewTransportId) {
      return;
    }

    const match = items.find((item) => item.id === reviewTransportId && item.canReview);
    if (match?.id) {
      setReviewTarget({
        transportId: match.id,
        counterpartName: match.counterpartName,
        routeLabel: `${match.originCity} → ${match.destinationCity}`,
      });
    }

    const nextParams = new URLSearchParams(searchParams);
    nextParams.delete("reviewTransportId");
    if (activeTab !== "upcoming" && !nextParams.get("tab")) {
      nextParams.set("tab", activeTab);
    }
    setSearchParams(nextParams, { replace: true });
  }, [activeTab, items, loading, reviewTransportId, searchParams, setSearchParams]);

  const pendingReviews = useMemo(
    () => items.filter((item) => item.canReview && Boolean(item.id)),
    [items]
  );

  const handlePageChange = (_event: React.ChangeEvent<unknown>, nextPage: number) => {
    const nextParams = new URLSearchParams(searchParams);
    if (nextPage <= 1) {
      nextParams.delete("page");
    } else {
      nextParams.set("page", String(nextPage));
    }
    setSearchParams(nextParams);
  };

  const handleTabChange = (_event: React.SyntheticEvent, nextTab: ScheduleTab) => {
    const nextParams = new URLSearchParams(searchParams);
    if (nextTab === "upcoming") {
      nextParams.delete("tab");
    } else {
      nextParams.set("tab", nextTab);
    }
    nextParams.delete("page");
    setSearchParams(nextParams);
  };

  const handleRoleChange = (_event: React.MouseEvent<HTMLElement>, nextRole: RoleFilter | null) => {
    if (!nextRole) return;
    const nextParams = new URLSearchParams(searchParams);
    if (nextRole === "all") {
      nextParams.delete("role");
    } else {
      nextParams.set("role", nextRole);
    }
    nextParams.delete("page");
    setSearchParams(nextParams);
  };

  const emptyStateMessage =
    activeTab === "past"
      ? t("schedule.emptyPast")
      : activeTab === "needsAction"
        ? t("schedule.emptyNeedsAction")
        : activeTab === "cancelledDeclined"
          ? t("schedule.emptyCancelledDeclined")
          : activeTab === "needsReview"
            ? t("schedule.emptyNeedsReview")
            : t("schedule.emptyState");

  const openScheduleClone = (item: ScheduleItemModel, reverseRoute: boolean) => {
    const source = resolveScheduleCloneSource(item);
    if (!source) return;
    setCloneTarget({
      adId: source.adId,
      adType: source.adType,
      originCity: item.originCity,
      destinationCity: item.destinationCity,
      reverseRoute,
      hasStops: source.adType === "Offer",
    });
  };

  // Accepted rides that already departed but remain active in the Upcoming tab (ride in progress).
  const isActiveUpcomingRide = (item: ScheduleItemModel): boolean =>
    activeTab === "upcoming" && isRideInProgress(item);

  const renderScheduleActions = (item: ScheduleItemModel, isMobile: boolean) => {
    const cloneSource = resolveScheduleCloneSource(item);
    const showInlineRepeatButtons =
      Boolean(cloneSource) && (activeTab === "past" || isPastOrTerminalScheduleStatus(item.status));
    const showInlineNoShow = Boolean(item.canReportNoShow && item.id && isActiveUpcomingRide(item));
    const hasSecondaryActions =
      canCancelScheduleItem(item) ||
      (item.canReportNoShow && Boolean(item.id) && !showInlineNoShow) ||
      (Boolean(cloneSource) && !showInlineRepeatButtons);
    const isBusy =
      decidingId === item.id ||
      completingId === item.id ||
      checkingInId === item.id ||
      reportingNoShow ||
      disputingNoShow ||
      cancelling;

    return (
      <Stack
        direction="row"
        spacing={1}
        justifyContent={isMobile ? "flex-start" : "flex-end"}
        alignItems="center"
        flexWrap="wrap"
        useFlexGap
        sx={isMobile ? { mt: 1.5 } : undefined}
      >
        {item.canDecide && item.id ? (
          <>
            <Button
              variant="contained"
              color="success"
              size="small"
              disabled={isBusy}
              onClick={() => void handleDecision(item.id!, "accept")}
            >
              {t("matching.accept")}
            </Button>
            <Button
              variant="outlined"
              color="error"
              size="small"
              disabled={isBusy}
              onClick={() => void handleDecision(item.id!, "decline")}
            >
              {t("matching.decline")}
            </Button>
          </>
        ) : null}
        {item.canReview && item.id ? (
          <Button
            variant="contained"
            color="warning"
            size="small"
            startIcon={<StarIcon fontSize="small" />}
            onClick={() =>
              setReviewTarget({
                transportId: item.id!,
                counterpartName: item.counterpartName,
                routeLabel: `${item.originCity} → ${item.destinationCity}`,
              })
            }
          >
            {t("reviews.rateRide")}
          </Button>
        ) : item.hasReviewed ? (
          <Chip size="small" color="success" variant="outlined" label={t("reviews.reviewed")} />
        ) : null}
        {item.canComplete && item.id ? (
          <Button
            variant="contained"
            color="success"
            size="small"
            disabled={isBusy}
            onClick={() => void handleConfirmComplete(item.id!)}
          >
            {t("matching.confirmComplete")}
          </Button>
        ) : null}
        {showInlineNoShow ? (
          <Button
            variant="outlined"
            color="error"
            size="small"
            disabled={isBusy}
            onClick={() => {
              setLifecycleSuccess(null);
              setLifecycleError(null);
              setNoShowTargetId(item.id!);
            }}
          >
            {t("matching.reportNoShow")}
          </Button>
        ) : null}
        {item.canDisputeNoShow && item.id ? (
          <Button
            variant="outlined"
            color="warning"
            size="small"
            disabled={isBusy}
            onClick={() => {
              setLifecycleSuccess(null);
              setLifecycleError(null);
              setDisputeNoShowTargetId(item.id!);
            }}
          >
            {t("matching.disputeNoShow")}
          </Button>
        ) : null}
        {item.status !== "Open" && item.id ? (
          <Badge badgeContent={item.unreadMessageCount ?? 0} color="error" max={99}>
            <Button
              variant="outlined"
              size="small"
              startIcon={<ChatIcon fontSize="small" />}
              aria-label={
                (item.unreadMessageCount ?? 0) > 0
                  ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: item.unreadMessageCount })})`
                  : undefined
              }
              onClick={() =>
                setChatTarget({
                  transportId: item.id!,
                  counterpartUserId: item.counterpartUserId,
                  counterpartName: item.counterpartName,
                  subtitle: `${item.originCity} → ${item.destinationCity}`,
                  readOnly: isMatchChatReadOnly(item.status),
                })
              }
            >
              {t("chat.openChat")}
            </Button>
          </Badge>
        ) : null}
        {item.status === "Accepted" && item.id && auth.token && item.startAt ? (
          <>
            <AddToCalendarMenu
              transportId={item.id}
              originCity={item.originCity}
              originAddress={item.originAddress}
              destinationCity={item.destinationCity}
              startAt={item.startAt}
              deepLinkPath={getDetailPath(item)}
              jwt={auth.token}
            />
            <Button
              variant="outlined"
              size="small"
              startIcon={<ShareIcon fontSize="small" />}
              onClick={() =>
                setShareTarget({
                  transportId: item.id!,
                  routeLabel: `${item.originCity} → ${item.destinationCity}`,
                })
              }
            >
              {t("trips.shareStatus")}
            </Button>
          </>
        ) : null}
        {showInlineRepeatButtons ? (
          <>
            <Button
              variant="contained"
              size="small"
              startIcon={<ReplayIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => openScheduleClone(item, false)}
            >
              {t("repeatRide.rideAgain")}
            </Button>
            <Button
              variant="outlined"
              size="small"
              startIcon={<SwapHorizIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => openScheduleClone(item, true)}
            >
              {t("repeatRide.postReturnTrip")}
            </Button>
          </>
        ) : null}
        <Button
          component={RouterLink}
          to={getDetailPath(item)}
          variant={
            item.canDecide || item.canComplete || item.canReview || showInlineRepeatButtons
              ? "outlined"
              : "contained"
          }
          size="small"
        >
          {t("common.view")}
        </Button>
        {hasSecondaryActions ? (
          <IconButton
            size="small"
            aria-label={t("schedule.moreActions")}
            onClick={(event) => setMoreMenuState({ anchorEl: event.currentTarget, item })}
          >
            <MoreVertIcon fontSize="small" />
          </IconButton>
        ) : null}
      </Stack>
    );
  };

  return (
    <Container maxWidth="lg" sx={{ my: 4 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={2}
        sx={{ mb: 2 }}
      >
        <Typography variant="h4" component="h1">
          {t("schedule.title")}
        </Typography>
        <ToggleButtonGroup
          value={roleFilter}
          exclusive
          onChange={handleRoleChange}
          size="small"
          aria-label={t("schedule.roleFilterLabel")}
        >
          <ToggleButton value="all">{t("schedule.roleAll")}</ToggleButton>
          <ToggleButton value="Driver">{t("schedule.roleDriver")}</ToggleButton>
          <ToggleButton value="Passenger">{t("schedule.rolePassenger")}</ToggleButton>
        </ToggleButtonGroup>
      </Stack>

      <Box sx={{ borderBottom: 1, borderColor: "divider", mb: 3 }}>
        <Tabs
          value={activeTab}
          onChange={handleTabChange}
          aria-label={t("schedule.tabsLabel")}
          variant="scrollable"
          scrollButtons="auto"
        >
          <Tab value="upcoming" label={t("schedule.tabUpcoming")} />
          <Tab
            value="needsAction"
            label={
              <Stack direction="row" spacing={0.75} alignItems="center">
                <span>{t("schedule.tabNeedsAction")}</span>
                {needsActionCount > 0 ? (
                  <Chip size="small" color="warning" label={needsActionCount} />
                ) : null}
              </Stack>
            }
          />
          <Tab value="past" label={t("schedule.tabPast")} />
          <Tab value="cancelledDeclined" label={t("schedule.tabCancelledDeclined")} />
          <Tab value="needsReview" label={t("schedule.tabNeedsReview")} />
        </Tabs>
      </Box>

      {auth.token ? <FrequentRoutesStrip /> : null}

      {reviewSuccessState ? (
        <Alert severity="success" onClose={() => setReviewSuccessState(null)} sx={{ mb: 2 }}>
          {reviewSuccessState === "published"
            ? t("reviews.submitSuccessPublished")
            : t("reviews.submitSuccess")}
        </Alert>
      ) : null}

      {cancelSuccess ? (
        <Alert severity="success" onClose={() => setCancelSuccess(false)} sx={{ mb: 2 }}>
          {t("matching.requestCancelled")}
        </Alert>
      ) : null}

      {cancelError ? (
        <Alert severity="error" onClose={() => setCancelError(null)} sx={{ mb: 2 }}>
          {cancelError}
        </Alert>
      ) : null}

      {lifecycleSuccess ? (
        <Alert severity="success" onClose={() => setLifecycleSuccess(null)} sx={{ mb: 2 }}>
          {lifecycleSuccess}
        </Alert>
      ) : null}

      {lifecycleError ? (
        <Alert severity="error" onClose={() => setLifecycleError(null)} sx={{ mb: 2 }}>
          {lifecycleError}
        </Alert>
      ) : null}

      {!loading && loadError === null && pendingReviews.length > 0 ? (
        <Alert
          severity="warning"
          icon={<StarIcon fontSize="inherit" />}
          sx={{ mb: 2 }}
          action={
            <Button
              color="warning"
              variant="contained"
              size="small"
              onClick={() => {
                const first = pendingReviews[0];
                if (first?.id) {
                  setReviewTarget({
                    transportId: first.id,
                    counterpartName: first.counterpartName,
                    routeLabel: `${first.originCity} → ${first.destinationCity}`,
                  });
                }
              }}
            >
              {t("reviews.rateRide")}
            </Button>
          }
        >
          <Typography variant="body2" fontWeight={600}>
            {t("schedule.pendingReviewsBanner", { count: pendingReviews.length })}
          </Typography>
          <Typography variant="caption" color="text.secondary" display="block">
            {t("schedule.pendingReviewsBlindNote")}
          </Typography>
          {pendingReviews.length === 1 ? (
            <Typography variant="caption" color="text.secondary" display="block">
              {pendingReviews[0].originCity} → {pendingReviews[0].destinationCity}
              {pendingReviews[0].counterpartName ? ` (${pendingReviews[0].counterpartName})` : ""}
            </Typography>
          ) : null}
        </Alert>
      ) : activeTab === "needsReview" && !loading && loadError === null ? (
        <Alert severity="info" variant="outlined" sx={{ mb: 2 }}>
          {t("schedule.pendingReviewsBlindNote")}
        </Alert>
      ) : null}

      {loading ? (
        <Stack spacing={2}>
          <Skeleton variant="rounded" height={64} />
          <Skeleton variant="rounded" height={64} />
          <Skeleton variant="rounded" height={64} />
        </Stack>
      ) : loadError !== null ? (
        serverUnreachable ? null : (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void loadSchedule()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("schedule.loadFailed")}
          </Alert>
        )
      ) : items.length === 0 ? (
        <Card variant="outlined">
          <CardContent>
            <Typography variant="body1" color="text.secondary" gutterBottom>
              {emptyStateMessage}
            </Typography>
            <Stack direction="row" spacing={2} sx={{ mt: 2 }}>
              <Button component={RouterLink} to="/transportoffers" variant="contained" size="small">
                {t("schedule.browseOffers")}
              </Button>
              <Button component={RouterLink} to="/transportneeds" variant="outlined" size="small">
                {t("schedule.browseNeeds")}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      ) : (
        <>
          {/* Desktop table view */}
          <TableContainer component={Paper} sx={{ display: { xs: "none", md: "block" } }}>
            <Table aria-label={t("schedule.title")}>
              <TableHead>
                <TableRow>
                  <TableCell>{t("schedule.colRole")}</TableCell>
                  <TableCell>{t("schedule.colRoute")}</TableCell>
                  <TableCell>{t("schedule.colStartAt")}</TableCell>
                  <TableCell>{t("schedule.colCounterpart")}</TableCell>
                  <TableCell>{t("schedule.colSeatsPrice")}</TableCell>
                  <TableCell>{t("schedule.colStatus")}</TableCell>
                  <TableCell align="right">{t("schedule.colAction")}</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((item) => {
                  const isPassenger = item.role === "Passenger";
                  const badge = scheduleStatusInfo(item.status);
                  const addressesText = formatScheduleAddresses(item);
                  const vehicleText = formatScheduleVehicle(item);
                  const offerId = item.transportOfferId;
                  const isSharingLive =
                    Boolean(item.liveLocation) || (offerId ? sharingOfferIds.has(offerId) : false);
                  const showPassengerLiveMap =
                    isPassenger && item.status === "Accepted" && Boolean(item.liveLocation);
                  return (
                    <Fragment key={`${item.id}-${item.targetAdType}`}>
                      <TableRow
                        sx={{
                          borderLeft: 4,
                          borderLeftColor: item.canReview
                            ? "warning.main"
                            : isPassenger
                              ? "primary.main"
                              : "info.main",
                          bgcolor: item.canReview
                            ? (theme) => alpha(theme.palette.warning.main, 0.08)
                            : undefined,
                        }}
                      >
                        <TableCell>
                          <Chip
                            label={
                              isPassenger ? t("schedule.rolePassenger") : t("schedule.roleDriver")
                            }
                            size="small"
                            sx={{
                              bgcolor: isPassenger ? "primary.main" : "info.main",
                              color: isPassenger ? "primary.contrastText" : "info.contrastText",
                            }}
                          />
                        </TableCell>
                        <TableCell>
                          <Typography variant="body2" fontWeight={600}>
                            {item.originCity} &rarr; {item.destinationCity}
                          </Typography>
                          {item.matchedPickupStop || item.matchedDropoffStop ? (
                            <Typography variant="caption" color="info.main" display="block">
                              {t("schedule.bookedSegment", {
                                from:
                                  formatMatchedStopLabel(item.matchedPickupStop) || item.originCity,
                                to:
                                  formatMatchedStopLabel(item.matchedDropoffStop) ||
                                  item.destinationCity,
                              })}
                            </Typography>
                          ) : null}
                          {addressesText ? (
                            <Typography variant="caption" color="text.secondary" display="block">
                              {addressesText}
                            </Typography>
                          ) : null}
                          {vehicleText ? (
                            <Stack
                              direction="row"
                              spacing={0.5}
                              alignItems="center"
                              sx={{ mt: 0.25 }}
                            >
                              <DirectionsCarIcon fontSize="inherit" color="action" />
                              <Typography variant="caption" color="text.secondary">
                                {vehicleText}
                              </Typography>
                            </Stack>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          {item.startAt ? ToTextHelper.dateToText(item.startAt, lang) : "-"}
                          {item.estimatedPickupAt ? (
                            <Typography variant="caption" color="text.secondary" display="block">
                              {t("schedule.estimatedPickup", {
                                time: ToTextHelper.dateToText(item.estimatedPickupAt, lang),
                              })}
                            </Typography>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          {item.counterpartName ? (
                            item.counterpartUserId ? (
                              <Link
                                component={RouterLink}
                                to={`/users/${item.counterpartUserId}`}
                                underline="hover"
                              >
                                {item.counterpartName}
                              </Link>
                            ) : (
                              item.counterpartName
                            )
                          ) : (
                            t("schedule.waitingForCounterpart")
                          )}
                          {item.counterpartPhoneNumber ? (
                            <Stack
                              direction="row"
                              spacing={0.5}
                              alignItems="center"
                              sx={{ mt: 0.25 }}
                            >
                              <PhoneIcon fontSize="inherit" color="action" />
                              <Link
                                href={`tel:${item.counterpartPhoneNumber}`}
                                variant="caption"
                                underline="hover"
                              >
                                {item.counterpartPhoneNumber}
                              </Link>
                            </Stack>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          <Typography variant="body2" noWrap>
                            {item.seatCount} {t("common.seat", { count: item.seatCount })} &bull;{" "}
                            {item.price ?? 0} €
                          </Typography>
                          {(item.acceptedPaymentMethods?.length ?? 0) > 0 ? (
                            <Box sx={{ mt: 0.5 }}>
                              <PaymentMethodChips
                                methods={item.acceptedPaymentMethods}
                                size="small"
                              />
                            </Box>
                          ) : null}
                          {(item.status === "Accepted" ||
                            item.status === "Completed" ||
                            item.status === "Open") &&
                          item.paymentInstructions ? (
                            <Typography
                              variant="caption"
                              color="text.secondary"
                              display="block"
                              sx={{ mt: 0.5 }}
                            >
                              <strong>{t("ads.payment.instructionsTitle")}</strong>{" "}
                              {item.paymentInstructions}
                            </Typography>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          <Stack
                            direction="row"
                            spacing={0.75}
                            alignItems="center"
                            flexWrap="wrap"
                            useFlexGap
                          >
                            <Chip label={badge.label} color={badge.color} size="small" />
                            {isActiveUpcomingRide(item) ? (
                              <Chip
                                label={t("schedule.inProgress")}
                                color="secondary"
                                size="small"
                                variant="outlined"
                              />
                            ) : null}
                            <DecisionDeadlineChip
                              status={item.status}
                              decisionCutoffAtUtc={item.decisionCutoffAtUtc}
                              canDecide={item.canDecide}
                            />
                            {item.hasDisputedNoShow ? (
                              <Chip
                                label={t("matching.noShowDisputedBadge")}
                                color="warning"
                                size="small"
                                variant="outlined"
                              />
                            ) : null}
                            {item.canReview ? (
                              <Chip
                                label={t("reviews.pendingBadge")}
                                color="warning"
                                size="small"
                                variant="outlined"
                                icon={<StarIcon fontSize="small" />}
                              />
                            ) : null}
                          </Stack>
                          {item.status === "Cancelled" && item.cancellationReason ? (
                            <Typography
                              variant="caption"
                              color="text.secondary"
                              display="block"
                              sx={{ mt: 0.5 }}
                            >
                              <strong>{t("matching.cancellationReasonLabel")}</strong>{" "}
                              {item.cancellationReason}
                            </Typography>
                          ) : null}
                          {item.status === "NoShow" && item.noShowReason ? (
                            <Typography
                              variant="caption"
                              color="text.secondary"
                              display="block"
                              sx={{ mt: 0.5 }}
                            >
                              <strong>{t("matching.noShowNoteLabel")}</strong> {item.noShowReason}
                            </Typography>
                          ) : null}
                          <RideCheckInControls
                            transportId={item.id}
                            status={item.status}
                            canConfirmAttendance={item.canConfirmAttendance}
                            canCheckIn={item.canCheckIn}
                            ownCheckIn={isPassenger ? item.passengerCheckIn : item.driverCheckIn}
                            counterpartCheckIn={
                              isPassenger ? item.driverCheckIn : item.passengerCheckIn
                            }
                            counterpartRole={isPassenger ? "Driver" : "Passenger"}
                            disabled={checkingInId === item.id}
                            onCheckIn={handleCheckIn}
                          />
                          {item.canShareLiveLocation && offerId ? (
                            <Box sx={{ mt: 1 }}>
                              <FormControlLabel
                                control={
                                  <Switch
                                    size="small"
                                    inputProps={{ role: "switch" }}
                                    checked={isSharingLive}
                                    disabled={togglingOfferId === offerId}
                                    onChange={() =>
                                      void handleToggleLiveLocation(offerId, isSharingLive)
                                    }
                                  />
                                }
                                label={
                                  <Typography variant="caption" color="text.secondary">
                                    {isSharingLive
                                      ? t("matching.liveLocation.sharingActive")
                                      : t("matching.liveLocation.shareToggle")}
                                  </Typography>
                                }
                              />
                              {isSharingLive ? (
                                <Typography
                                  variant="caption"
                                  color="text.secondary"
                                  display="block"
                                >
                                  {t("matching.liveLocation.shareHint")}
                                </Typography>
                              ) : null}
                            </Box>
                          ) : null}
                        </TableCell>
                        <TableCell align="right">{renderScheduleActions(item, false)}</TableCell>
                      </TableRow>
                      {showPassengerLiveMap && item.liveLocation ? (
                        <TableRow>
                          <TableCell colSpan={7} sx={{ pt: 0, pb: 2, borderTop: 0 }}>
                            <Suspense fallback={<Skeleton variant="rounded" height={200} />}>
                              <LiveDriverMap
                                liveLocation={item.liveLocation}
                                driverLabel={item.counterpartName}
                                pickupPoint={item.matchedPickupStop}
                                dropoffPoint={item.matchedDropoffStop}
                                compact
                              />
                            </Suspense>
                          </TableCell>
                        </TableRow>
                      ) : null}
                    </Fragment>
                  );
                })}
              </TableBody>
            </Table>
          </TableContainer>

          {/* Mobile stacked cards view */}
          <Stack spacing={2} sx={{ display: { xs: "flex", md: "none" } }}>
            {items.map((item) => {
              const isPassenger = item.role === "Passenger";
              const badge = scheduleStatusInfo(item.status);
              const addressesText = formatScheduleAddresses(item);
              const vehicleText = formatScheduleVehicle(item);
              const offerId = item.transportOfferId;
              const isSharingLive =
                Boolean(item.liveLocation) || (offerId ? sharingOfferIds.has(offerId) : false);
              const showPassengerLiveMap =
                isPassenger && item.status === "Accepted" && Boolean(item.liveLocation);
              return (
                <Card
                  key={`${item.id}-${item.targetAdType}-mobile`}
                  variant="outlined"
                  sx={{
                    borderLeft: 5,
                    borderLeftColor: item.canReview
                      ? "warning.main"
                      : isPassenger
                        ? "primary.main"
                        : "info.main",
                    bgcolor: item.canReview
                      ? (theme) => alpha(theme.palette.warning.main, 0.08)
                      : undefined,
                  }}
                >
                  <CardContent>
                    <Stack
                      direction="row"
                      justifyContent="space-between"
                      alignItems="center"
                      spacing={0.75}
                      flexWrap="wrap"
                      useFlexGap
                      sx={{ mb: 1 }}
                    >
                      <Chip
                        label={isPassenger ? t("schedule.rolePassenger") : t("schedule.roleDriver")}
                        size="small"
                        sx={{
                          bgcolor: isPassenger ? "primary.main" : "info.main",
                          color: isPassenger ? "primary.contrastText" : "info.contrastText",
                        }}
                      />
                      <Stack
                        direction="row"
                        spacing={0.75}
                        alignItems="center"
                        flexWrap="wrap"
                        useFlexGap
                      >
                        {item.hasDisputedNoShow ? (
                          <Chip
                            label={t("matching.noShowDisputedBadge")}
                            color="warning"
                            size="small"
                            variant="outlined"
                          />
                        ) : null}
                        {item.canReview ? (
                          <Chip
                            label={t("reviews.pendingBadge")}
                            color="warning"
                            size="small"
                            variant="outlined"
                            icon={<StarIcon fontSize="small" />}
                          />
                        ) : null}
                        <DecisionDeadlineChip
                          status={item.status}
                          decisionCutoffAtUtc={item.decisionCutoffAtUtc}
                          canDecide={item.canDecide}
                        />
                        <Chip label={badge.label} color={badge.color} size="small" />
                        {isActiveUpcomingRide(item) ? (
                          <Chip
                            label={t("schedule.inProgress")}
                            color="secondary"
                            size="small"
                            variant="outlined"
                          />
                        ) : null}
                      </Stack>
                    </Stack>
                    <Typography variant="subtitle1" fontWeight={600}>
                      {item.originCity} &rarr; {item.destinationCity}
                    </Typography>
                    {item.matchedPickupStop || item.matchedDropoffStop ? (
                      <Typography variant="body2" color="info.main">
                        {t("schedule.bookedSegment", {
                          from: formatMatchedStopLabel(item.matchedPickupStop) || item.originCity,
                          to:
                            formatMatchedStopLabel(item.matchedDropoffStop) || item.destinationCity,
                        })}
                      </Typography>
                    ) : null}
                    {addressesText ? (
                      <Typography variant="body2" color="text.secondary">
                        {addressesText}
                      </Typography>
                    ) : null}
                    <Typography variant="body2" sx={{ mt: 1 }}>
                      <strong>{t("schedule.colStartAt")}:</strong>{" "}
                      {item.startAt ? ToTextHelper.dateToText(item.startAt, lang) : "-"}
                    </Typography>
                    {item.estimatedPickupAt ? (
                      <Typography variant="body2" color="text.secondary">
                        {t("schedule.estimatedPickup", {
                          time: ToTextHelper.dateToText(item.estimatedPickupAt, lang),
                        })}
                      </Typography>
                    ) : null}
                    <Typography variant="body2">
                      <strong>{t("schedule.colCounterpart")}:</strong>{" "}
                      {item.counterpartName ? (
                        item.counterpartUserId ? (
                          <Link
                            component={RouterLink}
                            to={`/users/${item.counterpartUserId}`}
                            underline="hover"
                          >
                            {item.counterpartName}
                          </Link>
                        ) : (
                          item.counterpartName
                        )
                      ) : (
                        t("schedule.waitingForCounterpart")
                      )}
                    </Typography>
                    {item.counterpartPhoneNumber ? (
                      <Typography variant="body2">
                        <strong>{t("schedule.phoneLabel")}:</strong>{" "}
                        <Link href={`tel:${item.counterpartPhoneNumber}`} underline="hover">
                          {item.counterpartPhoneNumber}
                        </Link>
                      </Typography>
                    ) : null}
                    {vehicleText ? (
                      <Typography variant="body2">
                        <strong>{t("schedule.vehicleLabel")}:</strong> {vehicleText}
                      </Typography>
                    ) : null}
                    <Typography variant="body2">
                      <strong>{t("schedule.colSeatsPrice")}:</strong> {item.seatCount}{" "}
                      {t("common.seat", { count: item.seatCount })} &bull; {item.price ?? 0} €
                    </Typography>
                    {(item.acceptedPaymentMethods?.length ?? 0) > 0 ? (
                      <Box sx={{ mt: 0.75 }}>
                        <PaymentMethodChips methods={item.acceptedPaymentMethods} size="small" />
                      </Box>
                    ) : null}
                    {(item.status === "Accepted" ||
                      item.status === "Completed" ||
                      item.status === "Open") &&
                    item.paymentInstructions ? (
                      <Alert severity="info" variant="outlined" sx={{ mt: 1 }}>
                        <Typography variant="body2">
                          <strong>{t("ads.payment.instructionsTitle")}</strong>{" "}
                          {item.paymentInstructions}
                        </Typography>
                      </Alert>
                    ) : null}
                    {item.status === "Cancelled" && item.cancellationReason ? (
                      <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
                        <strong>{t("matching.cancellationReasonLabel")}</strong>{" "}
                        {item.cancellationReason}
                      </Typography>
                    ) : null}
                    {item.status === "NoShow" && item.noShowReason ? (
                      <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
                        <strong>{t("matching.noShowNoteLabel")}</strong> {item.noShowReason}
                      </Typography>
                    ) : null}
                    <RideCheckInControls
                      transportId={item.id}
                      status={item.status}
                      canConfirmAttendance={item.canConfirmAttendance}
                      canCheckIn={item.canCheckIn}
                      ownCheckIn={isPassenger ? item.passengerCheckIn : item.driverCheckIn}
                      counterpartCheckIn={isPassenger ? item.driverCheckIn : item.passengerCheckIn}
                      counterpartRole={isPassenger ? "Driver" : "Passenger"}
                      disabled={checkingInId === item.id}
                      onCheckIn={handleCheckIn}
                    />
                    {item.canShareLiveLocation && offerId ? (
                      <Box sx={{ mt: 1 }}>
                        <FormControlLabel
                          control={
                            <Switch
                              size="small"
                              inputProps={{ role: "switch" }}
                              checked={isSharingLive}
                              disabled={togglingOfferId === offerId}
                              onChange={() => void handleToggleLiveLocation(offerId, isSharingLive)}
                            />
                          }
                          label={
                            <Typography variant="caption" color="text.secondary">
                              {isSharingLive
                                ? t("matching.liveLocation.sharingActive")
                                : t("matching.liveLocation.shareToggle")}
                            </Typography>
                          }
                        />
                        {isSharingLive ? (
                          <Typography variant="caption" color="text.secondary" display="block">
                            {t("matching.liveLocation.shareHint")}
                          </Typography>
                        ) : null}
                      </Box>
                    ) : null}
                    {showPassengerLiveMap && item.liveLocation ? (
                      <Box sx={{ mt: 1.5 }}>
                        <Suspense fallback={<Skeleton variant="rounded" height={180} />}>
                          <LiveDriverMap
                            liveLocation={item.liveLocation}
                            driverLabel={item.counterpartName}
                            pickupPoint={item.matchedPickupStop}
                            dropoffPoint={item.matchedDropoffStop}
                            compact
                          />
                        </Suspense>
                      </Box>
                    ) : null}
                    {renderScheduleActions(item, true)}
                  </CardContent>
                </Card>
              );
            })}
          </Stack>

          {totalPages > 1 ? (
            <Stack alignItems="center" spacing={1} sx={{ mt: 3 }}>
              <Typography variant="body2" color="text.secondary">
                {t("common.showingOf", {
                  shown: items.length,
                  total: totalCount,
                })}
              </Typography>
              <Pagination
                count={totalPages}
                page={page}
                onChange={handlePageChange}
                color="primary"
                aria-label={t("schedule.paginationAria")}
              />
            </Stack>
          ) : null}
        </>
      )}

      {auth.token ? (
        <>
          <RideChatDrawer
            open={Boolean(chatTarget)}
            transportId={chatTarget?.transportId ?? null}
            counterpartUserId={chatTarget?.counterpartUserId}
            counterpartName={chatTarget?.counterpartName}
            subtitle={chatTarget?.subtitle}
            readOnly={chatTarget?.readOnly}
            jwt={auth.token}
            onClose={() => setChatTarget(null)}
            onMessagesRead={handleChatRead}
          />
          <ReviewDialog
            open={Boolean(reviewTarget)}
            transportId={reviewTarget?.transportId ?? null}
            counterpartName={reviewTarget?.counterpartName}
            routeLabel={reviewTarget?.routeLabel}
            jwt={auth.token}
            onClose={() => setReviewTarget(null)}
            onSubmitted={handleReviewSubmitted}
          />
          <CancelMatchDialog
            open={Boolean(cancelTarget)}
            busy={cancelling}
            matchStatus={cancelTarget?.status}
            startAt={cancelTarget?.startAt}
            onClose={() => setCancelTarget(null)}
            onConfirm={handleConfirmCancel}
          />
          <ReportNoShowDialog
            open={Boolean(noShowTargetId)}
            busy={reportingNoShow}
            onClose={() => setNoShowTargetId(null)}
            onConfirm={handleConfirmNoShow}
          />
          <DisputeNoShowDialog
            open={Boolean(disputeNoShowTargetId)}
            busy={disputingNoShow}
            onClose={() => setDisputeNoShowTargetId(null)}
            onConfirm={handleConfirmDisputeNoShow}
          />
          <Menu
            anchorEl={moreMenuState?.anchorEl ?? null}
            open={Boolean(moreMenuState)}
            onClose={() => setMoreMenuState(null)}
          >
            {moreMenuState?.item && resolveScheduleCloneSource(moreMenuState.item) ? (
              <MenuItem
                onClick={() => {
                  const target = moreMenuState.item;
                  setMoreMenuState(null);
                  openScheduleClone(target, false);
                }}
              >
                <ListItemText>{t("repeatRide.rideAgain")}</ListItemText>
              </MenuItem>
            ) : null}
            {moreMenuState?.item && resolveScheduleCloneSource(moreMenuState.item) ? (
              <MenuItem
                onClick={() => {
                  const target = moreMenuState.item;
                  setMoreMenuState(null);
                  openScheduleClone(target, true);
                }}
              >
                <ListItemText>{t("repeatRide.postReturnTrip")}</ListItemText>
              </MenuItem>
            ) : null}
            {moreMenuState?.item.canReportNoShow &&
            moreMenuState.item.id &&
            !isActiveUpcomingRide(moreMenuState.item) ? (
              <MenuItem
                disabled={reportingNoShow || completingId === moreMenuState.item.id}
                onClick={() => {
                  const targetId = moreMenuState.item.id!;
                  setMoreMenuState(null);
                  setLifecycleSuccess(null);
                  setLifecycleError(null);
                  setNoShowTargetId(targetId);
                }}
              >
                <ListItemText sx={{ color: "error.main" }}>
                  {t("matching.reportNoShow")}
                </ListItemText>
              </MenuItem>
            ) : null}
            {moreMenuState && canCancelScheduleItem(moreMenuState.item) ? (
              <MenuItem
                disabled={cancelling}
                onClick={() => {
                  const target = moreMenuState.item;
                  setMoreMenuState(null);
                  setCancelSuccess(false);
                  setCancelError(null);
                  setCancelTarget({
                    id: target.id!,
                    status: target.status,
                    startAt: target.startAt,
                  });
                }}
              >
                <ListItemText sx={{ color: "error.main" }}>{t("common.cancel")}</ListItemText>
              </MenuItem>
            ) : null}
          </Menu>
          <TripShareDialog
            open={Boolean(shareTarget)}
            transportId={shareTarget?.transportId ?? null}
            routeLabel={shareTarget?.routeLabel}
            jwt={auth.token}
            onClose={() => setShareTarget(null)}
          />
          <CloneRideDialog
            target={cloneTarget}
            jwt={auth.token}
            onClose={() => setCloneTarget(null)}
          />
        </>
      ) : null}
    </Container>
  );
};

export default MySchedule;
