import CampaignIcon from "@mui/icons-material/CampaignOutlined";
import NotificationsActiveOutlinedIcon from "@mui/icons-material/NotificationsActiveOutlined";
import {
  Alert,
  Box,
  Button,
  Chip,
  FormControl,
  InputLabel,
  MenuItem,
  Pagination,
  Paper,
  Select,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useSearchParams } from "react-router-dom";
import type {
  BroadcastOfferMessageResponse,
  MaskedLocationModel,
  RideLocationUpdatedEvent,
  StopLocationModel,
  TransportAdListModel,
  TransportMatchModel,
  VehicleModel,
} from "../../api/types";
import { CVehicles } from "../../configuration";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { getSegmentRemainingSeats } from "../../helpers/multiStopHelpers";
import { useScrollOnError } from "../../hooks/useScrollOnError";
import {
  BaseService,
  isEmailVerificationRequiredError,
  isScheduleConflictError,
} from "../../services/BaseService";
import { RealtimeService } from "../../services/RealtimeService";
import { TransportService } from "../../services/TransportService";
import type { OfferFormValues, RequestFormValues } from "../../validation/schemas";
import BroadcastMessageDialog from "../chat/BroadcastMessageDialog";
import EmailVerificationRequiredBanner from "../EmailVerificationRequiredBanner";
import RideChatDrawer from "../chat/RideChatDrawer";
import Errors from "../Errors";
import ReportDialog from "../moderation/ReportDialog";
import ReviewDialog from "../reviews/ReviewDialog";
import TripShareDialog from "../trips/TripShareDialog";
import CancelMatchDialog from "./CancelMatchDialog";
import DisputeNoShowDialog from "./DisputeNoShowDialog";
import {
  ActiveUserMatchCard,
  type ChatTarget,
  isMatchChatReadOnly,
  MatchCard,
  type MatchRouteInfo,
  type ReportUserTarget,
} from "./MatchCard";
import { applyRideCheckInEvent, type CheckInActionStatus } from "./RideCheckInControls";
import OfferForNeedForm from "./OfferForNeedForm";
import ReportNoShowDialog from "./ReportNoShowDialog";
import RequestForOfferForm from "./RequestForOfferForm";

export function applyRideLocationToMatch(
  match: TransportMatchModel,
  event: RideLocationUpdatedEvent
): TransportMatchModel {
  if (match.transportOfferId !== event.transportOfferId || match.status !== "Accepted") {
    return match;
  }

  if (
    !event.isActive ||
    typeof event.latitude !== "number" ||
    typeof event.longitude !== "number" ||
    !event.updatedAtUtc ||
    !event.expiresAtUtc
  ) {
    return { ...match, liveLocation: null };
  }

  return {
    ...match,
    liveLocation: {
      latitude: event.latitude,
      longitude: event.longitude,
      heading: event.heading ?? null,
      updatedAtUtc: event.updatedAtUtc,
      expiresAtUtc: event.expiresAtUtc,
    },
  };
}

export interface RideMatchingSectionProps {
  type: "need" | "offer";
  adId: string;
  adOwnerUserId?: string;
  adOwnerName?: string | null;
  isOwner: boolean;
  isExpired?: boolean;
  routeLabel?: string;
  defaultCount: number;
  remainingSeats?: number;
  defaultPrice: number;
  startAt?: string | null;
  routeInfo?: MatchRouteInfo;
  instantBookEnabled?: boolean;
  instantBookMinRating?: number | null;
  instantBookEligible?: boolean | null;
  instantBookIneligibleReason?: string | null;
  startLocation?: MaskedLocationModel | null;
  destinationLocation?: MaskedLocationModel | null;
  stopLocations?: StopLocationModel[];
  legRemainingSeatCounts?: number[] | null;
  selectedPickupStopId?: string | null;
  selectedDropoffStopId?: string | null;
  formOpenTrigger?: number;
  isOnWaitlist?: boolean;
  waitlistCount?: number;
  waitlistRequestedSeats?: number | null;
  jwt: string;
  onMatchesChanged?: () => void;
  onActiveMatchCountChange?: (count: number) => void;
}

const RideMatchingSection = ({
  type,
  adId,
  adOwnerUserId,
  adOwnerName,
  isOwner,
  isExpired = false,
  routeLabel,
  defaultCount,
  remainingSeats,
  defaultPrice,
  startAt,
  routeInfo,
  instantBookEnabled = false,
  instantBookMinRating = null,
  instantBookEligible = null,
  instantBookIneligibleReason = null,
  startLocation = null,
  destinationLocation = null,
  stopLocations = [],
  legRemainingSeatCounts = null,
  selectedPickupStopId = null,
  selectedDropoffStopId = null,
  formOpenTrigger = 0,
  isOnWaitlist = false,
  waitlistCount = 0,
  waitlistRequestedSeats = null,
  jwt,
  onMatchesChanged,
  onActiveMatchCountChange,
}: RideMatchingSectionProps) => {
  const { t } = useTranslation();
  const [searchParams, setSearchParams] = useSearchParams();
  const isNeed = type === "need";
  const canUseInstantBook = instantBookEnabled && instantBookEligible !== false;
  const orderedStops = useMemo(
    () => [...stopLocations].sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0)),
    [stopLocations]
  );
  const maxAvailableLegSeats = useMemo(() => {
    if (!isNeed && legRemainingSeatCounts && legRemainingSeatCounts.length > 0) {
      return Math.max(...legRemainingSeatCounts);
    }
    return remainingSeats;
  }, [isNeed, legRemainingSeatCounts, remainingSeats]);
  const selectedSegmentRemainingSeats = useMemo(() => {
    if (isNeed) return undefined;
    if (orderedStops.length > 0 && legRemainingSeatCounts && legRemainingSeatCounts.length > 0) {
      const pickupIdx = selectedPickupStopId
        ? orderedStops.findIndex((s) => s.id === selectedPickupStopId)
        : -1;
      const boardIdx = pickupIdx >= 0 ? 1 + pickupIdx : 0;
      const dropoffIdx = selectedDropoffStopId
        ? orderedStops.findIndex((s) => s.id === selectedDropoffStopId)
        : -1;
      const alightIdx =
        dropoffIdx >= 0 && 1 + dropoffIdx > boardIdx ? 1 + dropoffIdx : orderedStops.length + 1;
      return getSegmentRemainingSeats(legRemainingSeatCounts, boardIdx, alightIdx, defaultCount);
    }
    return maxAvailableLegSeats;
  }, [
    defaultCount,
    isNeed,
    legRemainingSeatCounts,
    maxAvailableLegSeats,
    orderedStops,
    selectedDropoffStopId,
    selectedPickupStopId,
  ]);
  const isOfferFull =
    !isNeed && typeof maxAvailableLegSeats === "number" && maxAvailableLegSeats <= 0;
  const isSelectedSegmentFull =
    !isNeed &&
    typeof selectedSegmentRemainingSeats === "number" &&
    selectedSegmentRemainingSeats <= 0;
  const maxRequestSeats =
    !isNeed && typeof maxAvailableLegSeats === "number"
      ? Math.max(1, maxAvailableLegSeats)
      : defaultCount;
  const maxWaitlistSeats = Math.max(1, defaultCount);
  const waitlistSeatOptions = useMemo(
    () => Array.from({ length: maxWaitlistSeats }, (_, idx) => idx + 1),
    [maxWaitlistSeats]
  );
  const [matches, setMatches] = useState<TransportMatchModel[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);
  const [emailVerificationRequired, setEmailVerificationRequired] = useState(false);
  const [feedbackTriggerCount, setFeedbackTriggerCount] = useState(0);
  const hasErrorFeedback = emailVerificationRequired || actionErrors.length > 0;
  const errorFeedbackRef = useScrollOnError(hasErrorFeedback, feedbackTriggerCount, true);

  const reportActionErrors = (messages: string[]) => {
    setActionErrors(messages);
    setFeedbackTriggerCount((c) => c + 1);
  };

  const reportEmailVerificationRequired = () => {
    setEmailVerificationRequired(true);
    setFeedbackTriggerCount((c) => c + 1);
  };
  const [actionMessage, setActionMessage] = useState<string | null>(null);
  const [fallbackNotice, setFallbackNotice] = useState<string | null>(null);
  const [showSubmitForm, setShowSubmitForm] = useState(false);
  const [editingMatchId, setEditingMatchId] = useState<string | null>(null);
  const [savedVehicles, setSavedVehicles] = useState<VehicleModel[]>([]);
  const [selectedVehicleId, setSelectedVehicleId] = useState("");
  const [activeOffers, setActiveOffers] = useState<TransportAdListModel[]>([]);
  const [selectedExistingOfferId, setSelectedExistingOfferId] = useState("");
  const [busyId, setBusyId] = useState<string | null>(null);
  const [cancelTargetId, setCancelTargetId] = useState<string | null>(null);
  const [noShowTargetId, setNoShowTargetId] = useState<string | null>(null);
  const [disputeNoShowTargetId, setDisputeNoShowTargetId] = useState<string | null>(null);
  const [reportTarget, setReportTarget] = useState<ReportUserTarget | null>(null);
  const [reportSuccess, setReportSuccess] = useState(false);
  const [reviewTarget, setReviewTarget] = useState<{
    transportId: string;
    counterpartName?: string | null;
    routeLabel?: string | null;
  } | null>(null);
  const [reviewSuccess, setReviewSuccess] = useState(false);
  const [chatTarget, setChatTarget] = useState<ChatTarget | null>(null);
  const [broadcastDialogOpen, setBroadcastDialogOpen] = useState(false);
  const [shareTransportId, setShareTransportId] = useState<string | null>(null);
  const [onWaitlist, setOnWaitlist] = useState(isOnWaitlist);
  const [activeWaitlistSeats, setActiveWaitlistSeats] = useState<number | null>(
    isOnWaitlist ? (waitlistRequestedSeats ?? 1) : null
  );
  const [waitlistSeatCount, setWaitlistSeatCount] = useState(1);
  const [waitlistBusy, setWaitlistBusy] = useState(false);
  const requestIdRef = useRef(0);
  const tokenRef = useRef(jwt);
  tokenRef.current = jwt;
  const hasToken = Boolean(jwt);
  const currentUserId = getUserIdFromToken(jwt);
  const chatTargetRef = useRef(chatTarget);
  chatTargetRef.current = chatTarget;
  const onMatchesChangedRef = useRef(onMatchesChanged);
  onMatchesChangedRef.current = onMatchesChanged;
  const onActiveMatchCountChangeRef = useRef(onActiveMatchCountChange);
  onActiveMatchCountChangeRef.current = onActiveMatchCountChange;

  const handleChatRead = useCallback((transportId: string) => {
    setMatches((prev) =>
      prev.map((m) => (m.id === transportId ? { ...m, unreadMessageCount: 0 } : m))
    );
  }, []);

  const loadMatches = useCallback(
    async (options?: { silent?: boolean }) => {
      const token = tokenRef.current;
      if (!adId || !hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
        if (!options?.silent) {
          setLoading(false);
        }
        return;
      }
      const reqId = ++requestIdRef.current;
      if (!options?.silent) {
        setLoading(true);
        setLoadError(null);
      }

      const res = isNeed
        ? await TransportService.getForNeed(adId, token, page)
        : await TransportService.getForOffer(adId, token, page);

      if (reqId !== requestIdRef.current) return;

      if (res.ok && res.data) {
        const nextTotalPages = Math.max(1, res.data.totalPages ?? 1);
        setTotalPages(nextTotalPages);
        setLoadError(null);
        if (page > nextTotalPages) {
          setPage(nextTotalPages);
        } else {
          const items = res.data.items ?? [];
          setMatches(items);
          const activeCount = items.filter(
            (m) => m.status === "Submitted" || m.status === "Accepted"
          ).length;
          onActiveMatchCountChangeRef.current?.(activeCount);
        }
      } else if (!options?.silent) {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }
      if (!options?.silent) {
        setLoading(false);
      }
    },
    [adId, currentUserId, hasToken, isNeed, page]
  );

  useEffect(() => {
    setPage(1);
  }, [adId, type]);

  useEffect(() => {
    setOnWaitlist(isOnWaitlist);
    setActiveWaitlistSeats(isOnWaitlist ? (waitlistRequestedSeats ?? 1) : null);
  }, [adId, isOnWaitlist, waitlistRequestedSeats]);

  useEffect(() => {
    setWaitlistSeatCount((prev) => Math.min(maxWaitlistSeats, Math.max(1, prev)));
  }, [maxWaitlistSeats]);

  useEffect(() => {
    if (formOpenTrigger > 0 && !isOwner && !isNeed && !isExpired && !isOfferFull) {
      setShowSubmitForm(true);
    }
  }, [formOpenTrigger, isExpired, isNeed, isOfferFull, isOwner]);

  useEffect(() => {
    setShowSubmitForm(false);
    setEditingMatchId(null);
    setCancelTargetId(null);
    setNoShowTargetId(null);
    setDisputeNoShowTargetId(null);
    setReportTarget(null);
    setReportSuccess(false);
    setReviewTarget(null);
    setReviewSuccess(false);
    setChatTarget(null);
    setActionErrors([]);
    setEmailVerificationRequired(false);
    setActionMessage(null);
    setFallbackNotice(null);
    void loadMatches();
  }, [loadMatches]);

  useEffect(() => {
    const token = tokenRef.current;
    if (!adId || !hasToken || !token) {
      return;
    }

    const unsubMatchStatus = RealtimeService.subscribeMatchStatusChanged(token, (event) => {
      const isForThisAd = isNeed ? event.transportNeedId === adId : event.transportOfferId === adId;
      if (!isForThisAd) {
        return;
      }

      if (
        chatTargetRef.current?.transportId === event.transportId &&
        isMatchChatReadOnly(event.status)
      ) {
        setChatTarget((prev) => (prev ? { ...prev, readOnly: true } : prev));
      }

      if (event.status !== "Accepted") {
        setMatches((prev) =>
          prev.map((m) =>
            m.id === event.transportId ? { ...m, status: event.status, liveLocation: null } : m
          )
        );
      }

      void loadMatches({ silent: true });
      onMatchesChangedRef.current?.();
    });

    const unsubNotifs = RealtimeService.subscribeNotifications(token, (notification) => {
      if (notification.type !== "ChatMessageReceived" || !notification.relatedTransportId) {
        return;
      }
      const targetTransportId = notification.relatedTransportId;
      if (chatTargetRef.current?.transportId === targetTransportId) {
        return;
      }
      setMatches((prev) =>
        prev.map((m) =>
          m.id === targetTransportId
            ? { ...m, unreadMessageCount: (m.unreadMessageCount ?? 0) + 1 }
            : m
        )
      );
    });

    const unsubCheckIn = RealtimeService.subscribeRideCheckInUpdated(token, (event) => {
      const isForThisAd = isNeed ? event.transportNeedId === adId : event.transportOfferId === adId;
      if (!isForThisAd) {
        return;
      }
      setMatches((prev) => prev.map((m) => applyRideCheckInEvent(m, event)));
    });

    const unsubLiveLocation = RealtimeService.subscribeRideLocationUpdated(token, (event) => {
      setMatches((prev) => prev.map((m) => applyRideLocationToMatch(m, event)));
    });

    const unsubReconnect = RealtimeService.onReconnected(() => {
      void loadMatches({ silent: true });
    });

    return () => {
      unsubMatchStatus();
      unsubNotifs();
      unsubCheckIn();
      unsubLiveLocation();
      unsubReconnect();
    };
  }, [adId, currentUserId, hasToken, isNeed, loadMatches]);

  useEffect(() => {
    const now = Date.now();
    let nextExpiryMs: number | null = null;
    for (const match of matches) {
      const expiresAt = match.liveLocation?.expiresAtUtc;
      if (!expiresAt) continue;
      const parsed = Date.parse(expiresAt);
      if (!Number.isFinite(parsed) || parsed <= now) continue;
      if (nextExpiryMs === null || parsed < nextExpiryMs) {
        nextExpiryMs = parsed;
      }
    }
    if (nextExpiryMs === null) {
      return;
    }
    const delayMs = Math.min(Math.max(0, nextExpiryMs - now) + 50, 2_147_483_647);
    const timer = window.setTimeout(() => {
      const cutoff = Date.now();
      setMatches((prev) =>
        prev.map((m) => {
          const exp = m.liveLocation?.expiresAtUtc ? Date.parse(m.liveLocation.expiresAtUtc) : NaN;
          return Number.isFinite(exp) && exp <= cutoff ? { ...m, liveLocation: null } : m;
        })
      );
    }, delayMs);
    return () => window.clearTimeout(timer);
  }, [matches]);

  useEffect(() => {
    const token = tokenRef.current;
    if (!isNeed || isOwner || !hasToken || !token) {
      setSavedVehicles([]);
      setSelectedVehicleId("");
      setActiveOffers([]);
      setSelectedExistingOfferId("");
      return;
    }
    const controller = new AbortController();
    const minRequiredSeats = Math.max(1, defaultCount);
    const loadDriverOptions = async () => {
      const [vehiclesRes, offersRes] = await Promise.all([
        BaseService.getPaged<VehicleModel>(
          `${CVehicles}?page=1&pageSize=50`,
          token,
          controller.signal
        ),
        TransportService.getMyActiveOffers(token, 1, 50, controller.signal),
      ]);
      if (controller.signal.aborted) {
        return;
      }
      if (
        !vehiclesRes.aborted &&
        vehiclesRes.ok &&
        vehiclesRes.data &&
        vehiclesRes.data.items.length > 0
      ) {
        setSavedVehicles(vehiclesRes.data.items);
        const firstId = vehiclesRes.data.items[0].id ?? "";
        setSelectedVehicleId((prev) => prev || firstId);
      } else if (!vehiclesRes.aborted) {
        setSavedVehicles([]);
        setSelectedVehicleId("");
      }

      if (!offersRes.aborted && offersRes.ok && offersRes.data && offersRes.data.items.length > 0) {
        const items = offersRes.data.items;
        setActiveOffers(items);
        const firstEligible = items.find(
          (o) =>
            Boolean(o.id) && (o.remainingSeatCount ?? o.personSeatCount ?? 0) >= minRequiredSeats
        );
        setSelectedExistingOfferId((prev) => {
          if (prev && items.some((o) => o.id === prev)) {
            return prev;
          }
          return firstEligible?.id ?? "";
        });
      } else if (!offersRes.aborted) {
        setActiveOffers([]);
        setSelectedExistingOfferId("");
      }
    };
    void loadDriverOptions();
    return () => {
      controller.abort();
    };
  }, [currentUserId, defaultCount, hasToken, isNeed, isOwner]);

  const activeUserMatch = useMemo(
    () =>
      matches.find((m) => m.status === "Submitted" || m.status === "Accepted") ??
      matches[0] ??
      null,
    [matches]
  );

  useEffect(() => {
    if (
      editingMatchId &&
      (!activeUserMatch ||
        activeUserMatch.id !== editingMatchId ||
        activeUserMatch.status !== "Submitted" ||
        isExpired)
    ) {
      setEditingMatchId(null);
    }
  }, [activeUserMatch, editingMatchId, isExpired]);

  const canResubmitPriorMatch = Boolean(
    activeUserMatch &&
    (activeUserMatch.status === "Cancelled" || activeUserMatch.status === "Denied") &&
    !isExpired &&
    !isOfferFull
  );

  const cancelTarget = useMemo(
    () => matches.find((m) => m.id === cancelTargetId) ?? null,
    [matches, cancelTargetId]
  );

  const acceptedMatchCount = useMemo(
    () => matches.filter((m) => m.status === "Accepted").length,
    [matches]
  );

  const pendingMatches = useMemo(() => matches.filter((m) => m.status === "Submitted"), [matches]);

  const confirmedMatches = useMemo(() => matches.filter((m) => m.status === "Accepted"), [matches]);

  const historyMatches = useMemo(
    () => matches.filter((m) => m.status !== "Submitted" && m.status !== "Accepted"),
    [matches]
  );

  const confirmedSeatsCount = useMemo(
    () => confirmedMatches.reduce((sum, m) => sum + (m.personCount ?? 1), 0),
    [confirmedMatches]
  );

  const renderOwnerMatchCard = (match: TransportMatchModel) => (
    <MatchCard
      key={match.id}
      match={match}
      isNeed={isNeed}
      isBusy={busyId === match.id}
      jwt={jwt}
      routeInfo={routeInfo}
      startLocation={startLocation}
      destinationLocation={destinationLocation}
      onOpenChat={setChatTarget}
      onDecision={(matchId, action) => void handleDecision(matchId, action)}
      onRequestCancel={setCancelTargetId}
      onComplete={(matchId) => void handleComplete(matchId)}
      onReportNoShow={setNoShowTargetId}
      onDisputeNoShow={setDisputeNoShowTargetId}
      onReview={(m) => {
        const submitterName = m.submitter
          ? [m.submitter.firstName, m.submitter.lastName].filter(Boolean).join(" ") || null
          : null;
        setReviewSuccess(false);
        setReviewTarget({
          transportId: m.id!,
          counterpartName: submitterName,
          routeLabel: routeLabel ?? null,
        });
      }}
      onReportUser={setReportTarget}
      onShareTrip={setShareTransportId}
      onCheckIn={handleCheckIn}
    />
  );

  const stopManifestRows = useMemo(() => {
    if (!isOwner || isNeed || orderedStops.length === 0) {
      return [];
    }

    const acceptedMatches = matches.filter((m) => m.status === "Accepted");
    const routePoints = [
      {
        key: "origin",
        city: startLocation?.city || "-",
        stopId: null as string | null,
        isOrigin: true,
        isDest: false,
      },
      ...orderedStops.map((s, idx) => ({
        key: s.id ?? `stop-${idx}`,
        city: s.city,
        stopId: s.id ?? null,
        isOrigin: false,
        isDest: false,
      })),
      {
        key: "dest",
        city: destinationLocation?.city || "-",
        stopId: null as string | null,
        isOrigin: false,
        isDest: true,
      },
    ];

    const resolveBoardIdx = (m: TransportMatchModel): number => {
      if (m.matchedPickupStop?.stopId) {
        const idx = orderedStops.findIndex((s) => s.id === m.matchedPickupStop?.stopId);
        if (idx >= 0) return 1 + idx;
      }
      return 0;
    };

    const resolveAlightIdx = (m: TransportMatchModel): number => {
      if (m.matchedDropoffStop?.stopId) {
        const idx = orderedStops.findIndex((s) => s.id === m.matchedDropoffStop?.stopId);
        if (idx >= 0) return 1 + idx;
      }
      return routePoints.length - 1;
    };

    return routePoints.map((pt, ptIdx) => {
      const boarding: string[] = [];
      let boardingSeats = 0;
      const alighting: string[] = [];
      let alightingSeats = 0;
      let occupiedAfter = 0;

      for (const m of acceptedMatches) {
        const bIdx = resolveBoardIdx(m);
        const aIdx = resolveAlightIdx(m);
        const seats = m.personCount ?? 1;
        const name = m.submitter
          ? [m.submitter.firstName, m.submitter.lastName].filter(Boolean).join(" ") ||
            t("common.user")
          : t("common.user");

        if (bIdx === ptIdx) {
          boarding.push(`${name} (${seats})`);
          boardingSeats += seats;
        }
        if (aIdx === ptIdx) {
          alighting.push(`${name} (${seats})`);
          alightingSeats += seats;
        }
        if (ptIdx < routePoints.length - 1 && bIdx <= ptIdx && ptIdx < aIdx) {
          occupiedAfter += seats;
        }
      }

      return {
        ...pt,
        boarding,
        boardingSeats,
        alighting,
        alightingSeats,
        occupiedAfter: ptIdx < routePoints.length - 1 ? occupiedAfter : null,
      };
    });
  }, [destinationLocation?.city, isNeed, isOwner, matches, orderedStops, startLocation?.city, t]);

  const openChatParam = searchParams.get("openChat");
  useEffect(() => {
    if (loading || !openChatParam) {
      return;
    }

    let cancelled = false;
    const clearParam = () => {
      const nextParams = new URLSearchParams(searchParams);
      nextParams.delete("openChat");
      setSearchParams(nextParams, { replace: true });
    };

    const match = matches.find((m) => m.id === openChatParam);
    if (match?.id) {
      const submitterName = match.submitter
        ? [match.submitter.firstName, match.submitter.lastName].filter(Boolean).join(" ") || null
        : null;
      setChatTarget({
        transportId: match.id,
        counterpartUserId: isOwner ? (match.submitterUserId ?? null) : (adOwnerUserId ?? null),
        counterpartName: isOwner ? submitterName : (adOwnerName ?? null),
        readOnly: isMatchChatReadOnly(match.status),
      });
      clearParam();
      return;
    }

    const token = tokenRef.current;
    if (!token) {
      clearParam();
      return;
    }

    void TransportService.getById(openChatParam, token).then((res) => {
      if (cancelled) return;
      if (res.ok && res.data?.id) {
        const fetched = res.data;
        const submitterName = fetched.submitter
          ? [fetched.submitter.firstName, fetched.submitter.lastName].filter(Boolean).join(" ") ||
            null
          : null;
        setChatTarget({
          transportId: fetched.id,
          counterpartUserId: isOwner ? (fetched.submitterUserId ?? null) : (adOwnerUserId ?? null),
          counterpartName: isOwner ? submitterName : (adOwnerName ?? null),
          readOnly: isMatchChatReadOnly(fetched.status),
        });
      }
      clearParam();
    });

    return () => {
      cancelled = true;
    };
  }, [
    adOwnerName,
    adOwnerUserId,
    isOwner,
    loading,
    matches,
    openChatParam,
    searchParams,
    setSearchParams,
  ]);

  const handleBroadcastSent = (response: BroadcastOfferMessageResponse) => {
    if (response.skippedBlockedCount > 0) {
      setActionMessage(
        t("chat.broadcastPartialBlocked", {
          count: response.deliveredCount,
          delivered: response.deliveredCount,
          skipped: response.skippedBlockedCount,
        })
      );
    } else {
      setActionMessage(t("chat.broadcastSuccess", { count: response.deliveredCount }));
    }
  };

  const handleSubmitOffer = async (values: OfferFormValues) => {
    const token = tokenRef.current;
    if (!token) return;
    setActionErrors([]);
    setEmailVerificationRequired(false);
    setActionMessage(null);
    const payload = selectedExistingOfferId
      ? {
          existingOfferId: selectedExistingOfferId,
        }
      : {
          ...(selectedVehicleId
            ? { vehicleId: selectedVehicleId }
            : {
                vehicle: {
                  make: values.vehicleMake?.trim() || null,
                  model: values.vehicleModel?.trim() || null,
                  color: values.vehicleColor?.trim() || null,
                  number: (values.vehicleNumber ?? "").trim(),
                },
                saveVehicleToProfile: Boolean(values.saveVehicleToProfile),
              }),
          availableSeatCount: values.availableSeatCount,
          price: values.price,
          description: values.description?.trim() || null,
        };
    const res = await TransportService.offerForNeed(adId, payload, token);
    if (res.ok) {
      setShowSubmitForm(false);
      setActionMessage(t("matching.offerSubmitted"));
      await loadMatches();
    } else if (isEmailVerificationRequiredError(res)) {
      reportEmailVerificationRequired();
    } else {
      reportActionErrors(res.messages ?? [t("matching.offerSubmitFailed")]);
    }
  };

  const resolveInstantBookFallbackMessage = (reason?: string | null): string => {
    const ratingValue = instantBookMinRating ?? "";
    switch (reason) {
      case "EmailNotVerified":
        return t("matching.instantBookFallbackEmailNotVerified");
      case "MinRatingNotMet":
        return t("matching.instantBookFallbackMinRatingNotMet", { rating: ratingValue });
      case "EmailNotVerifiedAndMinRatingNotMet":
        return t("matching.instantBookFallbackBoth", { rating: ratingValue });
      case "ScheduleConflict":
        return t("matching.instantBookFallbackScheduleConflict");
      case "ReliabilityGuardrailNotMet":
        return t("matching.instantBookFallbackReliabilityGuardrail");
      default:
        return t("matching.instantBookFallbackGeneric");
    }
  };

  const handleSubmitRequest = async (values: RequestFormValues) => {
    const token = tokenRef.current;
    if (!token) return;
    setActionErrors([]);
    setEmailVerificationRequired(false);
    setActionMessage(null);
    setFallbackNotice(null);
    const res = await TransportService.requestForOffer(
      adId,
      {
        personCount: values.personCount,
        price: values.price,
        description: values.description?.trim() || null,
        ...(orderedStops.length > 0
          ? {
              pickupStopId: values.pickupStopId || null,
              dropoffStopId: values.dropoffStopId || null,
            }
          : {}),
      },
      token
    );
    if (res.ok) {
      setShowSubmitForm(false);
      if (res.data?.status === "Accepted") {
        setActionMessage(t("matching.instantBookedSuccess"));
      } else if (res.data?.instantBookFallback) {
        setFallbackNotice(resolveInstantBookFallbackMessage(res.data.instantBookFallbackReason));
      } else {
        setActionMessage(t("matching.requestSubmitted"));
      }
      await loadMatches();
      onMatchesChanged?.();
    } else if (isEmailVerificationRequiredError(res)) {
      reportEmailVerificationRequired();
    } else {
      reportActionErrors(res.messages ?? [t("matching.requestSubmitFailed")]);
    }
  };

  const handleUpdateRequest = async (values: RequestFormValues) => {
    const token = tokenRef.current;
    if (!token || !editingMatchId) return;
    setActionErrors([]);
    setEmailVerificationRequired(false);
    setActionMessage(null);
    setFallbackNotice(null);
    const res = await TransportService.updateRequest(
      editingMatchId,
      {
        personCount: values.personCount,
        price: values.price,
        description: values.description?.trim() || null,
      },
      token
    );
    if (res.ok) {
      setEditingMatchId(null);
      setActionMessage(t("matching.requestUpdated"));
      await loadMatches();
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.requestUpdateFailed")]);
    }
  };

  const handleDecision = async (matchId: string, action: "accept" | "decline") => {
    const token = tokenRef.current;
    if (!token) return;
    setBusyId(matchId);
    setActionErrors([]);
    setActionMessage(null);
    const res =
      action === "accept"
        ? await TransportService.accept(matchId, token)
        : await TransportService.decline(matchId, token);
    setBusyId(null);

    if (res.ok) {
      setActionMessage(
        action === "accept" ? t("matching.bookingAccepted") : t("matching.bookingDeclined")
      );
      await loadMatches();
      onMatchesChanged?.();
    } else if (isScheduleConflictError(res)) {
      reportActionErrors([t("matching.scheduleConflictError")]);
    } else {
      reportActionErrors(res.messages ?? [t("matching.actionFailed")]);
    }
  };

  const handleConfirmCancel = async (reason?: string) => {
    const token = tokenRef.current;
    if (!cancelTargetId || !token) return;
    setBusyId(cancelTargetId);
    setActionErrors([]);
    setActionMessage(null);
    const res = reason
      ? await TransportService.cancel(cancelTargetId, token, reason)
      : await TransportService.cancel(cancelTargetId, token);
    setBusyId(null);
    setCancelTargetId(null);

    if (res.ok) {
      setActionMessage(t("matching.requestCancelled"));
      await loadMatches();
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.cancelFailed")]);
    }
  };

  const handleComplete = async (matchId: string) => {
    const token = tokenRef.current;
    if (!token) return;
    setBusyId(matchId);
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.complete(matchId, token);
    setBusyId(null);

    if (res.ok) {
      setActionMessage(t("matching.completeSuccess"));
      await loadMatches();
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.completeFailed")]);
    }
  };

  const handleCheckIn = async (
    matchId: string,
    status: CheckInActionStatus,
    delayMinutes?: number | null
  ) => {
    const token = tokenRef.current;
    if (!token) return;
    setBusyId(matchId);
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.checkIn(
      matchId,
      { status, delayMinutes: delayMinutes ?? null },
      token
    );
    setBusyId(null);

    if (res.ok && res.data) {
      setMatches((prev) => prev.map((m) => (m.id === matchId ? res.data! : m)));
      setActionMessage(t("matching.checkIn.updateSuccess"));
    } else {
      reportActionErrors(res.messages ?? [t("matching.checkIn.updateFailed")]);
    }
  };

  const handleConfirmNoShow = async (reason?: string) => {
    const token = tokenRef.current;
    if (!noShowTargetId || !token) return;
    setBusyId(noShowTargetId);
    setActionErrors([]);
    setActionMessage(null);
    const res = reason
      ? await TransportService.reportNoShow(noShowTargetId, token, reason)
      : await TransportService.reportNoShow(noShowTargetId, token);
    setBusyId(null);
    setNoShowTargetId(null);

    if (res.ok) {
      setActionMessage(t("matching.noShowSuccess"));
      await loadMatches();
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.noShowFailed")]);
    }
  };

  const handleConfirmDisputeNoShow = async (reason: string) => {
    const token = tokenRef.current;
    if (!disputeNoShowTargetId || !token) return;
    setBusyId(disputeNoShowTargetId);
    setActionErrors([]);
    setActionMessage(null);
    const res = await TransportService.disputeNoShow(disputeNoShowTargetId, token, reason);
    setBusyId(null);
    setDisputeNoShowTargetId(null);

    if (res.ok) {
      setActionMessage(t("matching.disputeNoShowSuccess"));
      await loadMatches();
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.disputeNoShowFailed")]);
    }
  };

  const handleJoinWaitlist = async (requestedSeats: number) => {
    const token = tokenRef.current;
    if (!token || isNeed || isOwner) return;
    const normalizedSeats = Math.max(1, Math.min(maxWaitlistSeats, Math.trunc(requestedSeats)));
    setWaitlistBusy(true);
    setActionErrors([]);
    setActionMessage(null);

    const res = await TransportService.joinOfferWaitlist(adId, token, {
      requestedSeats: normalizedSeats,
    });
    setWaitlistBusy(false);
    if (res.ok) {
      const confirmedSeats = res.data?.requestedSeats ?? normalizedSeats;
      setOnWaitlist(true);
      setActiveWaitlistSeats(confirmedSeats);
      setActionMessage(t("matching.waitlistJoinedSuccess"));
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.waitlistJoinFailed")]);
      onMatchesChanged?.();
    }
  };

  const handleLeaveWaitlist = async () => {
    const token = tokenRef.current;
    if (!token || isNeed || isOwner) return;
    setWaitlistBusy(true);
    setActionErrors([]);
    setActionMessage(null);

    const res = await TransportService.leaveOfferWaitlist(adId, token);
    setWaitlistBusy(false);
    if (res.ok) {
      setOnWaitlist(false);
      setActiveWaitlistSeats(null);
      setActionMessage(t("matching.waitlistLeftSuccess"));
      onMatchesChanged?.();
    } else {
      reportActionErrors(res.messages ?? [t("matching.waitlistLeaveFailed")]);
      onMatchesChanged?.();
    }
  };

  const renderFullOfferWaitlistBlock = (marginTop?: number, noticeOverride?: string) => (
    <Stack spacing={1.25} alignItems="flex-start" sx={marginTop ? { mt: marginTop } : undefined}>
      <Alert severity={onWaitlist ? "success" : "info"} sx={{ width: "100%" }}>
        {onWaitlist
          ? t("matching.waitlistJoinedSeatsNotice", { count: activeWaitlistSeats ?? 1 })
          : (noticeOverride ?? t("matching.offerFullNotice"))}
      </Alert>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1.25}
        alignItems={{ xs: "stretch", sm: "center" }}
        sx={{ width: { xs: "100%", sm: "auto" } }}
      >
        {!onWaitlist ? (
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="offer-waitlist-seats-label">
              {t("matching.waitlistSeatsLabel")}
            </InputLabel>
            <Select
              labelId="offer-waitlist-seats-label"
              id="offer-waitlist-seats-select"
              label={t("matching.waitlistSeatsLabel")}
              value={waitlistSeatCount}
              disabled={waitlistBusy}
              inputProps={{ "data-testid": "offer-waitlist-seats-select" }}
              onChange={(e) => setWaitlistSeatCount(Number(e.target.value))}
            >
              {waitlistSeatOptions.map((seatOption) => (
                <MenuItem key={seatOption} value={seatOption}>
                  {t("matching.waitlistSeatOption", { count: seatOption })}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
        ) : null}
        <Button
          data-testid="offer-waitlist-toggle"
          variant={onWaitlist ? "outlined" : "contained"}
          color={onWaitlist ? "inherit" : "primary"}
          size="medium"
          disabled={waitlistBusy}
          startIcon={<NotificationsActiveOutlinedIcon fontSize="small" />}
          onClick={() =>
            void (onWaitlist ? handleLeaveWaitlist() : handleJoinWaitlist(waitlistSeatCount))
          }
        >
          {onWaitlist ? t("matching.waitlistLeave") : t("matching.waitlistJoin")}
        </Button>
      </Stack>
    </Stack>
  );

  return (
    <Box sx={{ mt: 3 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={1}
        sx={{ mb: 1.5 }}
      >
        <Typography variant="h6">
          {isOwner
            ? isNeed
              ? t("matching.ownerOffersHeading")
              : t("matching.ownerRequestsHeading")
            : isNeed
              ? t("matching.nonOwnerOfferHeading")
              : t("matching.nonOwnerRequestHeading")}
        </Typography>
        <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
          {!isNeed && isOwner && (waitlistCount > 0 || isOfferFull) ? (
            <Chip
              data-testid="offer-waitlist-demand"
              icon={<NotificationsActiveOutlinedIcon fontSize="small" />}
              size="small"
              color={waitlistCount > 0 ? "info" : "default"}
              variant="outlined"
              label={t("matching.waitlistDemandCount", { count: waitlistCount })}
            />
          ) : null}
          {!isNeed && isOwner && acceptedMatchCount >= 1 ? (
            <Button
              variant="outlined"
              size="small"
              startIcon={<CampaignIcon fontSize="small" />}
              onClick={() => setBroadcastDialogOpen(true)}
            >
              {t("chat.broadcastButton")}
            </Button>
          ) : null}
        </Stack>
      </Stack>

      {actionMessage ? (
        <Alert severity="success" sx={{ mb: 2 }}>
          {actionMessage}
        </Alert>
      ) : null}

      {fallbackNotice ? (
        <Alert severity="warning" sx={{ mb: 2 }}>
          {fallbackNotice}
        </Alert>
      ) : null}

      {reportSuccess ? (
        <Alert severity="success" onClose={() => setReportSuccess(false)} sx={{ mb: 2 }}>
          {t("moderation.submitSuccess")}
        </Alert>
      ) : null}

      {reviewSuccess ? (
        <Alert severity="success" onClose={() => setReviewSuccess(false)} sx={{ mb: 2 }}>
          {t("reviews.submitSuccess")}
        </Alert>
      ) : null}

      {hasErrorFeedback ? (
        <Box
          ref={errorFeedbackRef}
          tabIndex={-1}
          sx={{
            scrollMarginTop: { xs: "76px", md: "84px" },
            outline: "none",
          }}
        >
          {emailVerificationRequired ? (
            <EmailVerificationRequiredBanner jwt={jwt} sx={{ mb: 2 }} />
          ) : null}
          {actionErrors.length > 0 ? <Errors messages={actionErrors} /> : null}
        </Box>
      ) : null}

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rectangular" height={72} />
        </Stack>
      ) : loadError !== null ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadMatches()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError || t("matching.loadFailed")}
        </Alert>
      ) : isOwner ? (
        matches.length === 0 ? (
          <Typography variant="body2" color="text.secondary">
            {isNeed ? t("matching.noOffersYet") : t("matching.noRequestsYet")}
          </Typography>
        ) : (
          <Stack spacing={2}>
            {stopManifestRows.length > 0 ? (
              <Paper variant="outlined" sx={{ p: 2, borderRadius: 2 }}>
                <Typography variant="subtitle2" fontWeight={600} sx={{ mb: 1 }}>
                  {t("ads.stops.manifestTitle")}
                </Typography>
                {acceptedMatchCount === 0 ? (
                  <Typography variant="body2" color="text.secondary">
                    {t("ads.stops.manifestNoAccepted")}
                  </Typography>
                ) : (
                  <Stack spacing={1}>
                    {stopManifestRows.map((row) => (
                      <Box
                        key={row.key}
                        sx={{
                          display: "flex",
                          flexWrap: "wrap",
                          alignItems: "center",
                          justifyContent: "space-between",
                          gap: 1,
                          borderBottom: 1,
                          borderColor: "divider",
                          pb: 0.75,
                          "&:last-of-type": { borderBottom: 0, pb: 0 },
                        }}
                      >
                        <Box>
                          <Typography variant="body2" fontWeight={600}>
                            {row.city}
                          </Typography>
                          {row.boarding.length > 0 ? (
                            <Typography variant="caption" color="success.main" display="block">
                              {t("ads.stops.manifestBoarding", {
                                count: row.boardingSeats,
                                names: row.boarding.join(", "),
                              })}
                            </Typography>
                          ) : null}
                          {row.alighting.length > 0 ? (
                            <Typography variant="caption" color="text.secondary" display="block">
                              {t("ads.stops.manifestAlighting", {
                                count: row.alightingSeats,
                                names: row.alighting.join(", "),
                              })}
                            </Typography>
                          ) : null}
                        </Box>
                        {typeof row.occupiedAfter === "number" ? (
                          <Chip
                            size="small"
                            variant="outlined"
                            color={row.occupiedAfter >= defaultCount ? "warning" : "default"}
                            label={t("ads.stops.manifestOccupancy", {
                              occupied: row.occupiedAfter,
                              total: defaultCount,
                            })}
                          />
                        ) : null}
                      </Box>
                    ))}
                  </Stack>
                )}
              </Paper>
            ) : null}
            {pendingMatches.length > 0 ? (
              <Box>
                <Stack direction="row" spacing={1} alignItems="center" sx={{ mb: 1 }}>
                  <Typography variant="subtitle1" fontWeight={600}>
                    {isNeed ? t("matching.groupPendingOffers") : t("matching.groupPendingRequests")}
                  </Typography>
                  <Chip size="small" color="warning" label={pendingMatches.length} />
                </Stack>
                <Stack spacing={1.5}>{pendingMatches.map(renderOwnerMatchCard)}</Stack>
              </Box>
            ) : null}
            {confirmedMatches.length > 0 ? (
              <Box>
                <Stack
                  direction="row"
                  spacing={1}
                  alignItems="center"
                  flexWrap="wrap"
                  useFlexGap
                  sx={{ mb: 1 }}
                >
                  <Typography variant="subtitle1" fontWeight={600}>
                    {isNeed
                      ? t("matching.groupConfirmedOffers")
                      : t("matching.groupConfirmedPassengers")}
                  </Typography>
                  <Chip size="small" color="success" label={confirmedMatches.length} />
                  {!isNeed ? (
                    <Chip
                      size="small"
                      variant="outlined"
                      color="success"
                      label={t("matching.confirmedSeatsSummary", {
                        confirmed: confirmedSeatsCount,
                        total: defaultCount,
                      })}
                    />
                  ) : null}
                </Stack>
                <Stack spacing={1.5}>{confirmedMatches.map(renderOwnerMatchCard)}</Stack>
              </Box>
            ) : null}
            {historyMatches.length > 0 ? (
              <Box>
                <Stack direction="row" spacing={1} alignItems="center" sx={{ mb: 1 }}>
                  <Typography variant="subtitle1" fontWeight={600} color="text.secondary">
                    {t("matching.groupHistory")}
                  </Typography>
                  <Chip size="small" variant="outlined" label={historyMatches.length} />
                </Stack>
                <Stack spacing={1.5}>{historyMatches.map(renderOwnerMatchCard)}</Stack>
              </Box>
            ) : null}
            {totalPages > 1 ? (
              <Box sx={{ display: "flex", justifyContent: "center", pt: 1 }}>
                <Pagination
                  count={totalPages}
                  page={page}
                  onChange={(_e, nextPage) => setPage(nextPage)}
                  color="primary"
                />
              </Box>
            ) : null}
          </Stack>
        )
      ) : activeUserMatch ? (
        <Box>
          <ActiveUserMatchCard
            match={activeUserMatch}
            isNeed={isNeed}
            isBusy={busyId === activeUserMatch.id}
            jwt={jwt}
            routeInfo={routeInfo}
            startLocation={startLocation}
            destinationLocation={destinationLocation}
            adOwnerUserId={adOwnerUserId}
            adOwnerName={adOwnerName}
            canEdit={
              !isNeed &&
              activeUserMatch.status === "Submitted" &&
              !isExpired &&
              editingMatchId !== activeUserMatch.id
            }
            canRequestAgain={canResubmitPriorMatch && !showSubmitForm}
            onOpenChat={setChatTarget}
            onEdit={() => {
              setActionErrors([]);
              setActionMessage(null);
              setFallbackNotice(null);
              setEditingMatchId(activeUserMatch.id ?? null);
            }}
            onRequestCancel={setCancelTargetId}
            onComplete={(matchId) => void handleComplete(matchId)}
            onReportNoShow={setNoShowTargetId}
            onDisputeNoShow={setDisputeNoShowTargetId}
            onReview={(m) => {
              setReviewSuccess(false);
              setReviewTarget({
                transportId: m.id!,
                counterpartName: adOwnerName ?? null,
                routeLabel: routeLabel ?? null,
              });
            }}
            onRequestAgain={() => {
              setActionErrors([]);
              setActionMessage(null);
              setFallbackNotice(null);
              setShowSubmitForm(true);
            }}
            onReportUser={setReportTarget}
            onShareTrip={setShareTransportId}
            onCheckIn={handleCheckIn}
          />
          {!isNeed &&
          activeUserMatch.status === "Submitted" &&
          !isExpired &&
          editingMatchId === activeUserMatch.id ? (
            <Box sx={{ mt: 2 }}>
              <RequestForOfferForm
                isEditing
                defaultCount={maxRequestSeats}
                totalSeats={defaultCount}
                defaultPrice={defaultPrice}
                initialPersonCount={activeUserMatch.personCount ?? 1}
                initialPrice={activeUserMatch.price ?? defaultPrice}
                initialDescription={activeUserMatch.description ?? ""}
                startCity={startLocation?.city}
                destinationCity={destinationLocation?.city}
                startLat={startLocation?.latitude}
                startLng={startLocation?.longitude}
                destLat={destinationLocation?.latitude}
                destLng={destinationLocation?.longitude}
                startAt={startAt}
                stopLocations={orderedStops}
                legRemainingSeatCounts={legRemainingSeatCounts}
                initialPickupStopId={activeUserMatch.matchedPickupStop?.stopId ?? null}
                initialDropoffStopId={activeUserMatch.matchedDropoffStop?.stopId ?? null}
                onSubmit={handleUpdateRequest}
                onCancel={() => setEditingMatchId(null)}
              />
            </Box>
          ) : null}
          {activeUserMatch.status === "Cancelled" || activeUserMatch.status === "Denied" ? (
            isExpired ? (
              <Alert severity="info" sx={{ mt: 1.5 }}>
                {isNeed ? t("matching.expiredNeedNotice") : t("matching.expiredOfferNotice")}
              </Alert>
            ) : isOfferFull ? (
              renderFullOfferWaitlistBlock(1.5)
            ) : showSubmitForm ? (
              <Box sx={{ mt: 2 }}>
                {isNeed ? (
                  <OfferForNeedForm
                    defaultCount={defaultCount}
                    defaultPrice={defaultPrice}
                    savedVehicles={savedVehicles}
                    selectedVehicleId={selectedVehicleId}
                    onSelectVehicle={setSelectedVehicleId}
                    activeOffers={activeOffers}
                    selectedExistingOfferId={selectedExistingOfferId}
                    onSelectExistingOffer={setSelectedExistingOfferId}
                    onSubmit={handleSubmitOffer}
                    onCancel={() => setShowSubmitForm(false)}
                  />
                ) : (
                  <RequestForOfferForm
                    defaultCount={maxRequestSeats}
                    totalSeats={defaultCount}
                    defaultPrice={defaultPrice}
                    instantBookEnabled={instantBookEnabled}
                    instantBookEligible={instantBookEligible}
                    instantBookIneligibleReason={instantBookIneligibleReason}
                    instantBookMinRating={instantBookMinRating}
                    startCity={startLocation?.city}
                    destinationCity={destinationLocation?.city}
                    startLat={startLocation?.latitude}
                    startLng={startLocation?.longitude}
                    destLat={destinationLocation?.latitude}
                    destLng={destinationLocation?.longitude}
                    startAt={startAt}
                    stopLocations={orderedStops}
                    legRemainingSeatCounts={legRemainingSeatCounts}
                    initialPickupStopId={selectedPickupStopId}
                    initialDropoffStopId={selectedDropoffStopId}
                    isOnWaitlist={onWaitlist}
                    waitlistRequestedSeats={activeWaitlistSeats}
                    waitlistBusy={waitlistBusy}
                    onJoinWaitlist={handleJoinWaitlist}
                    onLeaveWaitlist={handleLeaveWaitlist}
                    onSubmit={handleSubmitRequest}
                    onCancel={() => setShowSubmitForm(false)}
                  />
                )}
              </Box>
            ) : !isNeed && (onWaitlist || isSelectedSegmentFull) ? (
              renderFullOfferWaitlistBlock(
                1.5,
                isSelectedSegmentFull ? t("matching.waitlistSegmentFullNotice") : undefined
              )
            ) : null
          ) : null}
        </Box>
      ) : isExpired ? (
        <Alert severity="info">
          {isNeed ? t("matching.expiredNeedNotice") : t("matching.expiredOfferNotice")}
        </Alert>
      ) : isOfferFull ? (
        renderFullOfferWaitlistBlock()
      ) : !showSubmitForm ? (
        <Stack spacing={1.5} alignItems="flex-start">
          <Button
            variant="contained"
            color={canUseInstantBook && !isNeed ? "success" : "primary"}
            onClick={() => setShowSubmitForm(true)}
          >
            {isNeed
              ? t("matching.makeOffer")
              : canUseInstantBook
                ? t("matching.instantBookButton")
                : t("matching.submitRequest")}
          </Button>
          {!isNeed && (onWaitlist || isSelectedSegmentFull)
            ? renderFullOfferWaitlistBlock(
                0,
                isSelectedSegmentFull ? t("matching.waitlistSegmentFullNotice") : undefined
              )
            : null}
        </Stack>
      ) : isNeed ? (
        <OfferForNeedForm
          defaultCount={defaultCount}
          defaultPrice={defaultPrice}
          savedVehicles={savedVehicles}
          selectedVehicleId={selectedVehicleId}
          onSelectVehicle={setSelectedVehicleId}
          activeOffers={activeOffers}
          selectedExistingOfferId={selectedExistingOfferId}
          onSelectExistingOffer={setSelectedExistingOfferId}
          onSubmit={handleSubmitOffer}
          onCancel={() => setShowSubmitForm(false)}
        />
      ) : (
        <RequestForOfferForm
          defaultCount={maxRequestSeats}
          totalSeats={defaultCount}
          defaultPrice={defaultPrice}
          instantBookEnabled={instantBookEnabled}
          instantBookEligible={instantBookEligible}
          instantBookIneligibleReason={instantBookIneligibleReason}
          instantBookMinRating={instantBookMinRating}
          startCity={startLocation?.city}
          destinationCity={destinationLocation?.city}
          startLat={startLocation?.latitude}
          startLng={startLocation?.longitude}
          destLat={destinationLocation?.latitude}
          destLng={destinationLocation?.longitude}
          startAt={startAt}
          stopLocations={orderedStops}
          legRemainingSeatCounts={legRemainingSeatCounts}
          initialPickupStopId={selectedPickupStopId}
          initialDropoffStopId={selectedDropoffStopId}
          isOnWaitlist={onWaitlist}
          waitlistRequestedSeats={activeWaitlistSeats}
          waitlistBusy={waitlistBusy}
          onJoinWaitlist={handleJoinWaitlist}
          onLeaveWaitlist={handleLeaveWaitlist}
          onSubmit={handleSubmitRequest}
          onCancel={() => setShowSubmitForm(false)}
        />
      )}

      <CancelMatchDialog
        open={Boolean(cancelTargetId)}
        busy={Boolean(busyId)}
        matchStatus={cancelTarget?.status}
        startAt={startAt}
        onClose={() => setCancelTargetId(null)}
        onConfirm={handleConfirmCancel}
      />

      <ReportNoShowDialog
        open={Boolean(noShowTargetId)}
        busy={Boolean(busyId)}
        onClose={() => setNoShowTargetId(null)}
        onConfirm={handleConfirmNoShow}
      />

      <DisputeNoShowDialog
        open={Boolean(disputeNoShowTargetId)}
        busy={Boolean(busyId)}
        onClose={() => setDisputeNoShowTargetId(null)}
        onConfirm={handleConfirmDisputeNoShow}
      />

      <RideChatDrawer
        open={Boolean(chatTarget)}
        transportId={chatTarget?.transportId ?? null}
        counterpartUserId={chatTarget?.counterpartUserId}
        counterpartName={chatTarget?.counterpartName}
        readOnly={chatTarget?.readOnly}
        jwt={jwt}
        onClose={() => setChatTarget(null)}
        onMessagesRead={handleChatRead}
      />

      <ReportDialog
        open={Boolean(reportTarget)}
        targetUserId={reportTarget?.userId}
        targetUserName={reportTarget?.userName}
        jwt={jwt}
        onClose={() => setReportTarget(null)}
        onSubmitted={() => setReportSuccess(true)}
      />

      <ReviewDialog
        open={Boolean(reviewTarget)}
        transportId={reviewTarget?.transportId ?? null}
        counterpartName={reviewTarget?.counterpartName}
        routeLabel={reviewTarget?.routeLabel}
        jwt={jwt}
        onClose={() => setReviewTarget(null)}
        onSubmitted={(transportId) => {
          setReviewSuccess(true);
          setMatches((prev) =>
            prev.map((m) =>
              m.id === transportId ? { ...m, canReview: false, hasReviewed: true } : m
            )
          );
        }}
      />

      {!isNeed && isOwner ? (
        <BroadcastMessageDialog
          open={broadcastDialogOpen}
          offerId={adId}
          acceptedPassengerCount={acceptedMatchCount}
          jwt={jwt}
          onClose={() => setBroadcastDialogOpen(false)}
          onSent={handleBroadcastSent}
        />
      ) : null}

      <TripShareDialog
        open={Boolean(shareTransportId)}
        transportId={shareTransportId}
        routeLabel={
          routeInfo ? `${routeInfo.originCity} → ${routeInfo.destinationCity}` : undefined
        }
        jwt={jwt}
        onClose={() => setShareTransportId(null)}
      />
    </Box>
  );
};

export default RideMatchingSection;
