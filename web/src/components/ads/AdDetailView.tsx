import AccountBalanceOutlinedIcon from "@mui/icons-material/AccountBalanceOutlined";
import BlockIcon from "@mui/icons-material/BlockOutlined";
import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import ExpandLessIcon from "@mui/icons-material/ExpandLess";
import ExpandMoreIcon from "@mui/icons-material/ExpandMore";
import FlagIcon from "@mui/icons-material/FlagOutlined";
import ReplayIcon from "@mui/icons-material/Replay";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import {
  Alert,
  Box,
  Button,
  Chip,
  Divider,
  Grid,
  Link,
  Paper,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { lazy, Suspense, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useLocation } from "react-router-dom";
import type {
  ConfirmedPassengerModel,
  MaskedLocationModel,
  TransportNeedModel,
  TransportOfferModel,
} from "../../api/types";
import { formatVehicleTitle } from "../../helpers/adWizardHelpers";
import {
  computeEstimatedPickupIso,
  computeSegmentUnitPrice,
  computeStopCumulativePrices,
  getSegmentRemainingSeats,
  resolveInitialSegmentStopIds,
} from "../../helpers/multiStopHelpers";
import { estimateRouteMetrics, hasValidRouteCoordinates } from "../../helpers/routeMetrics";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import UserAvatar from "../common/UserAvatar";
import TravelerVibeChips, { hasTravelerVibe } from "../profile/TravelerVibeChips";
import CoTravelerBadge from "../reviews/CoTravelerBadge";
import RatingBadge, { RoleRatingBadge } from "../reviews/RatingBadge";
import ReliabilityBadges from "../reviews/ReliabilityBadges";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";
import InstantBookBadge, {
  formatInstantBookGuardrailsSummary,
  resolveInstantBookIneligibleMessage,
} from "./InstantBookBadge";
import CloneRideDialog, { type CloneRideTarget } from "./CloneRideDialog";
import PaymentMethodChips from "./PaymentMethodChips";
import PosterTrustPreview from "./PosterTrustPreview";
import RideMatchingSection from "./RideMatchingSection";
import RidePreferenceChips, { hasRidePreferences } from "./RidePreferenceChips";

const AdRoutePreview = lazy(() => import("../map/AdRoutePreview"));

function formatLocationLine(loc?: MaskedLocationModel | null, includeAddress = true): string {
  if (!loc) return "-";
  return [includeAddress ? loc.address : null, loc.city, loc.province, loc.country]
    .filter(Boolean)
    .join(", ");
}

export interface AdDetailViewProps {
  ad: TransportNeedModel | TransportOfferModel;
  type: "need" | "offer";
  count: number;
  isExpired: boolean;
  jwt?: string | null;
  deleting: boolean;
  reportSuccess: boolean;
  blockSuccess: boolean;
  blockUpcomingAcceptedWarning?: boolean;
  onStartEdit: () => void;
  onRequestDelete: () => void;
  onRideAgain?: () => void;
  onPostReturnTrip?: () => void;
  onOpenReport: () => void;
  onOpenBlock: () => void;
  onDismissReportSuccess: () => void;
  onDismissBlockSuccess: () => void;
  onMatchesChanged?: () => void;
  onActiveMatchCountChange?: (count: number) => void;
}

const AdDetailView = ({
  ad,
  type,
  count,
  isExpired,
  jwt,
  deleting,
  reportSuccess,
  blockSuccess,
  blockUpcomingAcceptedWarning = false,
  onStartEdit,
  onRequestDelete,
  onRideAgain,
  onPostReturnTrip,
  onOpenReport,
  onOpenBlock,
  onDismissReportSuccess,
  onDismissBlockSuccess,
  onMatchesChanged,
  onActiveMatchCountChange,
}: AdDetailViewProps) => {
  const { t, i18n } = useTranslation();
  const location = useLocation();
  const lang = normalizeLanguage(i18n.language);
  const isNeed = type === "need";
  const offerVehicle = !isNeed ? (ad as TransportOfferModel).vehicle : null;
  const rawOfferStops = !isNeed ? (ad as TransportOfferModel).stopLocations : undefined;
  const offerStops = useMemo(
    () =>
      !isNeed
        ? [...(rawOfferStops ?? [])].sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
        : [],
    [isNeed, rawOfferStops]
  );
  const remainingSeatCount = !isNeed ? (ad as TransportOfferModel).remainingSeatCount : undefined;
  const offerModel = !isNeed ? (ad as TransportOfferModel) : null;
  const confirmedPassengers: ConfirmedPassengerModel[] = offerModel?.confirmedPassengers ?? [];
  const hasBlockedCoPassenger = Boolean(offerModel?.hasBlockedCoPassenger);
  const instantBookEnabled = Boolean(offerModel?.instantBookEnabled);
  const instantBookVerifiedOnly = Boolean(offerModel?.instantBookVerifiedOnly);
  const instantBookExcludeRecentNoShows = Boolean(offerModel?.instantBookExcludeRecentNoShows);
  const instantBookMinRating = offerModel?.instantBookMinRating ?? null;
  const instantBookEligible = offerModel?.instantBookEligible ?? null;
  const instantBookIneligibleReason = offerModel?.instantBookIneligibleReason ?? null;
  const isInstantBookIneligible = instantBookEnabled && instantBookEligible === false;
  const instantBookRules = instantBookEnabled
    ? formatInstantBookGuardrailsSummary(
        instantBookVerifiedOnly,
        instantBookMinRating,
        t,
        instantBookExcludeRecentNoShows
      )
    : "";
  const hasRemaining = !isNeed && typeof remainingSeatCount === "number";
  const posterName = ad.poster
    ? [ad.poster.firstName, ad.poster.lastName].filter(Boolean).join(" ")
    : "";
  const isContactUnlocked = Boolean(ad.isOwner || ad.contactUnlocked || ad.poster?.contactUnlocked);
  const hasRouteCoords = hasValidRouteCoordinates(
    ad.startLocation?.latitude,
    ad.startLocation?.longitude,
    ad.destinationLocation?.latitude,
    ad.destinationLocation?.longitude
  );
  const legRemainingSeatCounts = offerModel?.legRemainingSeatCounts ?? null;
  const maxRemainingSeats =
    legRemainingSeatCounts && legRemainingSeatCounts.length > 0
      ? Math.max(...legRemainingSeatCounts)
      : remainingSeatCount;
  const isAllLegsFull = !isNeed && typeof maxRemainingSeats === "number" && maxRemainingSeats <= 0;

  const initialSegmentStops = useMemo(
    () =>
      !isNeed
        ? resolveInitialSegmentStopIds(location.search, offerStops)
        : { pickupStopId: null, dropoffStopId: null },
    [isNeed, location.search, offerStops]
  );

  const [selectedPickupStopId, setSelectedPickupStopId] = useState<string | null>(
    () => initialSegmentStops.pickupStopId
  );
  const [selectedDropoffStopId, setSelectedDropoffStopId] = useState<string | null>(
    () => initialSegmentStops.dropoffStopId
  );
  const [timelineTrigger, setTimelineTrigger] = useState(0);
  const [trustExpanded, setTrustExpanded] = useState(false);
  const [localCloneTarget, setLocalCloneTarget] = useState<CloneRideTarget | null>(null);

  const openCloneDialog = (reverseRoute: boolean) => {
    if (reverseRoute && onPostReturnTrip) {
      onPostReturnTrip();
      return;
    }
    if (!reverseRoute && onRideAgain) {
      onRideAgain();
      return;
    }
    if (!ad.id) return;
    setLocalCloneTarget({
      adId: ad.id,
      adType: isNeed ? "Need" : "Offer",
      originCity: ad.startLocation?.city ?? "",
      destinationCity: ad.destinationLocation?.city ?? "",
      reverseRoute,
      hasStops: !isNeed && offerStops.length > 0,
    });
  };

  useEffect(() => {
    setSelectedPickupStopId(initialSegmentStops.pickupStopId);
    setSelectedDropoffStopId(initialSegmentStops.dropoffStopId);
    setTimelineTrigger(0);
    setTrustExpanded(false);
  }, [ad.id, ad.userId, initialSegmentStops.dropoffStopId, initialSegmentStops.pickupStopId]);

  const cumulativePrices = useMemo(
    () =>
      offerStops.length > 0
        ? computeStopCumulativePrices(
            ad.price ?? 0,
            ad.startLocation,
            offerStops,
            ad.destinationLocation
          )
        : [],
    [ad.destinationLocation, ad.price, ad.startLocation, offerStops]
  );

  const selectedBoardIndex = useMemo(() => {
    if (isNeed || offerStops.length === 0 || !selectedPickupStopId) return 0;
    const idx = offerStops.findIndex((s) => s.id === selectedPickupStopId);
    return idx >= 0 ? 1 + idx : 0;
  }, [isNeed, offerStops, selectedPickupStopId]);

  const selectedAlightIndex = useMemo(() => {
    if (isNeed || offerStops.length === 0 || !selectedDropoffStopId) {
      return offerStops.length + 1;
    }
    const idx = offerStops.findIndex((s) => s.id === selectedDropoffStopId);
    return idx >= 0 && 1 + idx > selectedBoardIndex ? 1 + idx : offerStops.length + 1;
  }, [isNeed, offerStops, selectedBoardIndex, selectedDropoffStopId]);

  const hasActiveSubSegment =
    !isNeed &&
    offerStops.length > 0 &&
    (selectedBoardIndex > 0 || selectedAlightIndex < offerStops.length + 1) &&
    selectedBoardIndex < selectedAlightIndex;

  const displayedSummaryPrice = hasActiveSubSegment
    ? computeSegmentUnitPrice(
        ad.price ?? 0,
        ad.startLocation,
        offerStops,
        ad.destinationLocation,
        selectedBoardIndex,
        selectedAlightIndex
      )
    : (ad.price ?? 0);

  const displayedRemainingSeats =
    hasActiveSubSegment && legRemainingSeatCounts && legRemainingSeatCounts.length > 0
      ? getSegmentRemainingSeats(
          legRemainingSeatCounts,
          selectedBoardIndex,
          selectedAlightIndex,
          remainingSeatCount ?? count
        )
      : remainingSeatCount;

  const displayedPickupIso =
    hasActiveSubSegment && selectedBoardIndex > 0
      ? computeEstimatedPickupIso(ad.startAt, offerStops, selectedBoardIndex)
      : ad.startAt;

  const displayedStartCity =
    selectedBoardIndex > 0
      ? (offerStops[selectedBoardIndex - 1]?.city ?? ad.startLocation?.city ?? "")
      : (ad.startLocation?.city ?? "");
  const displayedDropoffCity =
    selectedAlightIndex <= offerStops.length
      ? (offerStops[selectedAlightIndex - 1]?.city ?? ad.destinationLocation?.city ?? "")
      : (ad.destinationLocation?.city ?? "");

  const canSelectStopsFromTimeline = Boolean(
    !isNeed && !ad.isOwner && jwt && !isExpired && !isAllLegsFull
  );

  const handleSelectBoardPoint = (stopId: string | null) => {
    setSelectedPickupStopId(stopId);
    if (selectedDropoffStopId) {
      const boardIdx = stopId ? 1 + offerStops.findIndex((s) => s.id === stopId) : 0;
      const alightIdx = 1 + offerStops.findIndex((s) => s.id === selectedDropoffStopId);
      if (alightIdx <= boardIdx) {
        setSelectedDropoffStopId(null);
      }
    }
    setTimelineTrigger((n) => n + 1);
  };

  const handleSelectDropoffPoint = (stopId: string | null) => {
    setSelectedDropoffStopId(stopId);
    if (selectedPickupStopId) {
      const alightIdx = stopId
        ? 1 + offerStops.findIndex((s) => s.id === stopId)
        : offerStops.length + 1;
      const boardIdx = 1 + offerStops.findIndex((s) => s.id === selectedPickupStopId);
      if (boardIdx >= alightIdx) {
        setSelectedPickupStopId(null);
      }
    }
    setTimelineTrigger((n) => n + 1);
  };

  const estimatedMinutes =
    hasRouteCoords &&
    typeof ad.startLocation?.latitude === "number" &&
    typeof ad.startLocation?.longitude === "number" &&
    typeof ad.destinationLocation?.latitude === "number" &&
    typeof ad.destinationLocation?.longitude === "number"
      ? estimateRouteMetrics(
          ad.startLocation.latitude,
          ad.startLocation.longitude,
          ad.destinationLocation.latitude,
          ad.destinationLocation.longitude,
          offerStops
            .filter(
              (s): s is typeof s & { latitude: number; longitude: number } =>
                typeof s.latitude === "number" && typeof s.longitude === "number"
            )
            .map((s) => ({ latitude: s.latitude, longitude: s.longitude }))
        ).estimatedMinutes
      : undefined;
  const matchRouteInfo = {
    originCity: ad.startLocation?.city ?? "",
    originAddress: isContactUnlocked ? ad.startLocation?.address : null,
    destinationCity: ad.destinationLocation?.city ?? "",
    destinationAddress: isContactUnlocked ? ad.destinationLocation?.address : null,
    startAt: ad.startAt,
    estimatedMinutes,
    deepLinkPath: `/${isNeed ? "transportneeds" : "transportoffers"}/${ad.id}`,
  };

  return (
    <Stack spacing={3}>
      <Grid container spacing={3}>
        <Grid item xs={12} md={6}>
          <Typography variant="subtitle2" color="text.secondary">
            {t("ads.fields.startLocation")}
          </Typography>
          <Typography variant="body1">
            {formatLocationLine(ad.startLocation, isContactUnlocked)}
          </Typography>
          {ad.startLocation?.description ? (
            <Typography variant="body2" color="text.secondary">
              {ad.startLocation.description}
            </Typography>
          ) : null}
        </Grid>

        <Grid item xs={12} md={6}>
          <Typography variant="subtitle2" color="text.secondary">
            {t("ads.fields.destinationLocation")}
          </Typography>
          <Typography variant="body1">
            {formatLocationLine(ad.destinationLocation, isContactUnlocked)}
          </Typography>
          {ad.destinationLocation?.description ? (
            <Typography variant="body2" color="text.secondary">
              {ad.destinationLocation.description}
            </Typography>
          ) : null}
        </Grid>

        {offerStops.length > 0 ? (
          <Grid item xs={12}>
            <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 0.75 }}>
              {t("ads.stops.timelineTitle")}
            </Typography>
            <Paper variant="outlined" sx={{ p: 2, borderRadius: 2 }}>
              <Stack spacing={1.25}>
                {[
                  {
                    key: "origin",
                    pointIndex: 0,
                    stopId: null as string | null,
                    city: ad.startLocation?.city ?? "-",
                    address: isContactUnlocked ? ad.startLocation?.address : null,
                    offsetMinutes: 0 as number | null,
                    isOrigin: true,
                    isDestination: false,
                  },
                  ...offerStops.map((stop, idx) => ({
                    key: stop.id ?? `stop-${idx}`,
                    pointIndex: idx + 1,
                    stopId: stop.id ?? null,
                    city: stop.city,
                    address: isContactUnlocked ? stop.address : null,
                    offsetMinutes: stop.estimatedOffsetMinutes ?? null,
                    isOrigin: false,
                    isDestination: false,
                  })),
                  {
                    key: "destination",
                    pointIndex: offerStops.length + 1,
                    stopId: null as string | null,
                    city: ad.destinationLocation?.city ?? "-",
                    address: isContactUnlocked ? ad.destinationLocation?.address : null,
                    offsetMinutes: null as number | null,
                    isOrigin: false,
                    isDestination: true,
                  },
                ].map((node) => {
                  const etaIso = node.isDestination
                    ? null
                    : computeEstimatedPickupIso(ad.startAt, offerStops, node.pointIndex);
                  const fare = cumulativePrices[node.pointIndex] ?? ad.price ?? 0;
                  const nextLegRemaining =
                    !node.isDestination &&
                    legRemainingSeatCounts &&
                    node.pointIndex < legRemainingSeatCounts.length
                      ? legRemainingSeatCounts[node.pointIndex]
                      : null;
                  const hasSegmentSelection =
                    selectedPickupStopId !== null ||
                    selectedDropoffStopId !== null ||
                    timelineTrigger > 0;
                  const isBoardSelected =
                    !node.isDestination &&
                    ((node.isOrigin && selectedPickupStopId === null && hasSegmentSelection) ||
                      (!node.isOrigin &&
                        node.stopId != null &&
                        selectedPickupStopId === node.stopId));
                  const isDropoffSelected =
                    !node.isOrigin &&
                    ((node.isDestination &&
                      selectedDropoffStopId === null &&
                      hasSegmentSelection) ||
                      (!node.isDestination &&
                        node.stopId != null &&
                        selectedDropoffStopId === node.stopId));
                  const label = [node.address, node.city].filter(Boolean).join(", ");

                  return (
                    <Box key={node.key}>
                      <Stack
                        direction={{ xs: "column", sm: "row" }}
                        justifyContent="space-between"
                        alignItems={{ xs: "flex-start", sm: "center" }}
                        spacing={1}
                      >
                        <Stack
                          direction="row"
                          spacing={1}
                          alignItems="center"
                          flexWrap="wrap"
                          useFlexGap
                        >
                          <Typography variant="body2" fontWeight={600}>
                            {node.isOrigin
                              ? t("ads.stops.timelineOrigin")
                              : node.isDestination
                                ? t("ads.stops.timelineDestination")
                                : `${node.pointIndex}.`}
                            {": "}
                            {label}
                          </Typography>
                          {etaIso && (
                            <Chip
                              size="small"
                              variant="outlined"
                              label={ToTextHelper.dateToText(etaIso, lang)}
                            />
                          )}
                          {!node.isOrigin &&
                            !node.isDestination &&
                            typeof node.offsetMinutes === "number" && (
                              <Chip
                                size="small"
                                variant="outlined"
                                label={t("ads.stops.offsetShort", { minutes: node.offsetMinutes })}
                              />
                            )}
                          <Chip
                            size="small"
                            color="primary"
                            variant="outlined"
                            label={`${fare} €`}
                          />
                        </Stack>

                        {canSelectStopsFromTimeline ? (
                          <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
                            {!node.isDestination ? (
                              <Button
                                size="small"
                                variant={isBoardSelected ? "contained" : "outlined"}
                                onClick={() =>
                                  handleSelectBoardPoint(node.isOrigin ? null : node.stopId)
                                }
                              >
                                {isBoardSelected
                                  ? t("ads.stops.timelineSelectedBoard")
                                  : t("ads.stops.timelineSelectBoard")}
                              </Button>
                            ) : null}
                            {!node.isOrigin ? (
                              <Button
                                size="small"
                                color="info"
                                variant={isDropoffSelected ? "contained" : "outlined"}
                                onClick={() =>
                                  handleSelectDropoffPoint(node.isDestination ? null : node.stopId)
                                }
                              >
                                {isDropoffSelected
                                  ? t("ads.stops.timelineSelectedDropoff")
                                  : t("ads.stops.timelineSelectDropoff")}
                              </Button>
                            ) : null}
                          </Stack>
                        ) : null}
                      </Stack>
                      {nextLegRemaining !== null ? (
                        <Typography
                          variant="caption"
                          color={nextLegRemaining > 0 ? "text.secondary" : "error.main"}
                          display="block"
                          sx={{ ml: 2, mt: 0.5 }}
                        >
                          ↓{" "}
                          {t("ads.stops.timelineLegSeats", {
                            remaining: nextLegRemaining,
                            total: count,
                          })}
                        </Typography>
                      ) : null}
                    </Box>
                  );
                })}
              </Stack>
            </Paper>
          </Grid>
        ) : null}

        <Grid item xs={12} sm={4}>
          <Typography variant="subtitle2" color="text.secondary">
            {t("ads.fields.startAt")}
          </Typography>
          <Typography variant="body1">
            {hasActiveSubSegment && selectedBoardIndex > 0
              ? displayedPickupIso
                ? ToTextHelper.dateToText(displayedPickupIso, lang)
                : t("ads.stops.offsetNotSpecified")
              : ad.startAt
                ? ToTextHelper.dateToText(ad.startAt, lang)
                : "-"}
          </Typography>
          {hasActiveSubSegment ? (
            <Typography variant="caption" color="text.secondary" display="block">
              {t("ads.card.matchedSegment", {
                from: displayedStartCity,
                to: displayedDropoffCity,
              })}
            </Typography>
          ) : null}
        </Grid>

        <Grid item xs={12} sm={4}>
          <Typography variant="subtitle2" color="text.secondary">
            {isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatsShort")}
          </Typography>
          <Typography variant="body1">
            {hasRemaining
              ? t("ads.card.seatsRemaining", { remaining: displayedRemainingSeats, total: count })
              : count}
          </Typography>
        </Grid>

        <Grid item xs={12} sm={4}>
          <Typography variant="subtitle2" color="text.secondary">
            {isNeed ? t("ads.fields.price") : t("ads.fields.pricePerSeat")}
          </Typography>
          <Typography variant="h6" color="primary.main">
            {isNeed
              ? `${ad.price ?? 0} €`
              : t("ads.fields.pricePerSeatValue", { price: displayedSummaryPrice })}
          </Typography>
          {hasActiveSubSegment && displayedSummaryPrice !== (ad.price ?? 0) ? (
            <Typography variant="caption" color="text.secondary" display="block">
              {t("ads.card.fullRoutePriceHint", { price: ad.price ?? 0 })}
            </Typography>
          ) : null}
        </Grid>

        {ad.description ? (
          <Grid item xs={12}>
            <Typography variant="subtitle2" color="text.secondary">
              {t("ads.fields.additionalInfo")}
            </Typography>
            <Typography variant="body1">{ad.description}</Typography>
          </Grid>
        ) : null}

        {offerVehicle ? (
          <Grid item xs={12}>
            <Typography variant="subtitle2" color="text.secondary">
              {t("ads.fields.vehicle")}
            </Typography>
            <Typography variant="body1">
              {formatVehicleTitle(offerVehicle) || t("common.vehicle")}
              {isContactUnlocked && offerVehicle.number ? ` (${offerVehicle.number})` : ""}
            </Typography>
          </Grid>
        ) : null}

        {!isNeed && (offerModel?.acceptedPaymentMethods?.length ?? 0) > 0 ? (
          <Grid item xs={12}>
            <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 0.75 }}>
              {t("ads.payment.detailTitle")}
            </Typography>
            <PaymentMethodChips methods={offerModel?.acceptedPaymentMethods} size="medium" />
            {isContactUnlocked && offerModel?.paymentInstructions ? (
              <Alert
                severity="info"
                variant="outlined"
                icon={<AccountBalanceOutlinedIcon fontSize="small" />}
                sx={{ mt: 1 }}
              >
                <Typography variant="body2">
                  <strong>{t("ads.payment.instructionsTitle")}</strong>{" "}
                  {offerModel.paymentInstructions}
                </Typography>
              </Alert>
            ) : !isContactUnlocked &&
              offerModel?.acceptedPaymentMethods?.includes("BankTransfer") ? (
              <Typography
                variant="caption"
                color="text.secondary"
                display="block"
                sx={{ mt: 0.75 }}
              >
                {t("ads.payment.instructionsMaskedNotice")}
              </Typography>
            ) : null}
          </Grid>
        ) : null}

        {hasRidePreferences(ad) ? (
          <Grid item xs={12}>
            <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 0.75 }}>
              {t("ads.preferences.detailTitle")}
            </Typography>
            <RidePreferenceChips preferences={ad} size="medium" />
          </Grid>
        ) : null}

        {instantBookEnabled ? (
          <Grid item xs={12}>
            <Alert
              severity={isInstantBookIneligible ? "info" : "success"}
              variant="outlined"
              icon={<BoltRoundedIcon fontSize="small" />}
            >
              <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                <InstantBookBadge
                  size="small"
                  color={isInstantBookIneligible ? "default" : "success"}
                />
                <Typography variant="body2">
                  {isInstantBookIneligible
                    ? resolveInstantBookIneligibleMessage(
                        instantBookIneligibleReason,
                        instantBookMinRating,
                        t
                      )
                    : t("ads.instantBook.detailDescription")}
                </Typography>
              </Stack>
              {instantBookRules ? (
                <Typography
                  variant="caption"
                  color="text.secondary"
                  display="block"
                  sx={{ mt: 0.5 }}
                >
                  {t("ads.instantBook.detailGuardrails", { rules: instantBookRules })}
                </Typography>
              ) : null}
            </Alert>
          </Grid>
        ) : null}
      </Grid>

      {hasRouteCoords && ad.startLocation && ad.destinationLocation ? (
        <Suspense fallback={<Skeleton variant="rounded" height={240} />}>
          <AdRoutePreview
            startLocation={ad.startLocation}
            destinationLocation={ad.destinationLocation}
            stopLocations={offerStops}
            isNeed={isNeed}
          />
        </Suspense>
      ) : null}

      <Divider />

      <Box>
        <Typography variant="h6" gutterBottom>
          {t("ads.detail.contactDetails")}
        </Typography>
        {ad.poster ? (
          <Stack spacing={0.5}>
            <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
              <UserAvatar
                firstName={ad.poster.firstName}
                lastName={ad.poster.lastName}
                avatarUrl={ad.poster.avatarUrl}
                size={40}
              />
              <Typography variant="body1">
                <strong>{t("ads.detail.name")}:</strong>{" "}
                {ad.userId && posterName ? (
                  <Link component={RouterLink} to={`/users/${ad.userId}`} underline="hover">
                    {posterName}
                  </Link>
                ) : (
                  posterName
                )}
              </Typography>
              <RatingBadge
                averageRating={ad.poster.averageRating}
                reviewCount={ad.poster.reviewCount}
              />
              <RoleRatingBadge
                reviewRole={isNeed ? "Passenger" : "Driver"}
                overallReviewCount={ad.poster.reviewCount}
                driverAverageRating={ad.poster.driverAverageRating}
                driverReviewCount={ad.poster.driverReviewCount}
                passengerAverageRating={ad.poster.passengerAverageRating}
                passengerReviewCount={ad.poster.passengerReviewCount}
              />
              <VerifiedEmailBadge verified={ad.poster.emailConfirmed} />
              {!ad.isOwner ? <CoTravelerBadge count={ad.priorCompletedRidesWithViewer} /> : null}
            </Stack>
            <ReliabilityBadges
              driverCompletedRidesCount={ad.poster.driverCompletedRidesCount}
              passengerCompletedRidesCount={ad.poster.passengerCompletedRidesCount}
              acceptedCancellationCount={ad.poster.acceptedCancellationCount}
              lateCancellationCount={ad.poster.lateCancellationCount}
              reliableCompletionRatePercent={ad.poster.reliableCompletionRatePercent}
              medianResponseMinutes={ad.poster.medianResponseMinutes}
            />
            {hasTravelerVibe(ad.poster) ? (
              <Box data-testid="poster-traveler-vibe-chips" sx={{ pt: 0.5 }}>
                <TravelerVibeChips
                  chattiness={ad.poster.chattiness}
                  musicPreference={ad.poster.musicPreference}
                  spokenLanguages={ad.poster.spokenLanguages}
                  size="small"
                  maxLanguages={3}
                />
              </Box>
            ) : null}
            {ad.userId ? (
              <Box sx={{ pt: 0.5 }}>
                <Button
                  size="small"
                  variant="text"
                  onClick={() => setTrustExpanded((prev) => !prev)}
                  endIcon={trustExpanded ? <ExpandLessIcon /> : <ExpandMoreIcon />}
                  aria-expanded={trustExpanded}
                  sx={{ px: 0 }}
                >
                  {trustExpanded
                    ? t("ads.detail.trustPreviewHide")
                    : t("ads.detail.trustPreviewShow")}
                </Button>
                <PosterTrustPreview userId={ad.userId} jwt={jwt} expanded={trustExpanded} />
              </Box>
            ) : null}
            {isContactUnlocked ? (
              <>
                {ad.poster.email ? (
                  <Typography variant="body1">
                    <strong>{t("auth.email")}:</strong>{" "}
                    <Link href={`mailto:${ad.poster.email}`}>{ad.poster.email}</Link>
                  </Typography>
                ) : null}
                <Typography variant="body1">
                  <strong>{t("auth.phone")}:</strong>{" "}
                  {ad.poster.phoneNumber ? (
                    <Link href={`tel:${ad.poster.phoneNumber}`}>{ad.poster.phoneNumber}</Link>
                  ) : (
                    t("common.notProvided")
                  )}
                </Typography>
              </>
            ) : (
              <Alert severity="info" sx={{ mt: 1 }}>
                {t("ads.detail.contactPrivacyNotice")}
              </Alert>
            )}
          </Stack>
        ) : (
          <Typography variant="body2" color="text.secondary">
            {t("ads.detail.noContactDetails")}
          </Typography>
        )}
      </Box>

      {!isNeed && (confirmedPassengers.length > 0 || hasBlockedCoPassenger) ? (
        <Box data-testid="confirmed-passengers-section">
          <Typography variant="h6" gutterBottom>
            {t("ads.detail.confirmedPassengersTitle")}
          </Typography>
          <Stack spacing={1.5}>
            {hasBlockedCoPassenger ? (
              <Alert severity="warning">{t("ads.detail.blockedCoPassengerWarning")}</Alert>
            ) : null}
            {confirmedPassengers.length > 0 ? (
              <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                <Stack spacing={1.25} divider={<Divider flexItem />}>
                  {confirmedPassengers.map((passenger, index) => {
                    const segmentLabel =
                      passenger.pickupCity && passenger.dropoffCity
                        ? `${passenger.pickupCity} → ${passenger.dropoffCity}`
                        : passenger.pickupCity || passenger.dropoffCity || "";
                    return (
                      <Stack
                        key={`${passenger.userId}-${index}`}
                        direction="row"
                        spacing={1}
                        alignItems="center"
                        flexWrap="wrap"
                        useFlexGap
                      >
                        <UserAvatar
                          firstName={passenger.firstName}
                          avatarUrl={passenger.avatarUrl}
                          size={28}
                        />
                        {jwt && passenger.userId ? (
                          <Link
                            component={RouterLink}
                            to={`/users/${passenger.userId}`}
                            underline="hover"
                            variant="body2"
                            fontWeight={600}
                          >
                            {passenger.firstName}
                          </Link>
                        ) : (
                          <Typography variant="body2" fontWeight={600}>
                            {passenger.firstName}
                          </Typography>
                        )}
                        <RatingBadge
                          averageRating={passenger.averageRating}
                          reviewCount={passenger.reviewCount}
                        />
                        <VerifiedEmailBadge verified={passenger.emailConfirmed} />
                        <Chip
                          size="small"
                          variant="outlined"
                          label={t("ads.detail.confirmedPassengerSeats", {
                            count: passenger.personCount,
                          })}
                        />
                        {segmentLabel ? (
                          <Typography variant="caption" color="text.secondary">
                            {segmentLabel}
                          </Typography>
                        ) : null}
                      </Stack>
                    );
                  })}
                </Stack>
              </Paper>
            ) : null}
          </Stack>
        </Box>
      ) : null}

      {ad.isOwner ? (
        <>
          <Divider />
          <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
            {!isExpired ? (
              <Button variant="contained" color="primary" onClick={onStartEdit}>
                {t("common.edit")}
              </Button>
            ) : null}
            <Button
              variant={isExpired ? "contained" : "outlined"}
              color="primary"
              startIcon={<ReplayIcon fontSize="small" />}
              onClick={() => openCloneDialog(false)}
            >
              {t("repeatRide.rideAgain")}
            </Button>
            <Button
              variant="outlined"
              color="primary"
              startIcon={<SwapHorizIcon fontSize="small" />}
              onClick={() => openCloneDialog(true)}
            >
              {t("repeatRide.postReturnTrip")}
            </Button>
            <Button variant="outlined" color="error" onClick={onRequestDelete} disabled={deleting}>
              {t("common.delete")}
            </Button>
          </Stack>
          <CloneRideDialog
            target={localCloneTarget}
            jwt={jwt}
            onClose={() => setLocalCloneTarget(null)}
          />
        </>
      ) : jwt ? (
        <Box>
          {reportSuccess ? (
            <Alert severity="success" onClose={onDismissReportSuccess} sx={{ mb: 1.5 }}>
              {t("moderation.submitSuccess")}
            </Alert>
          ) : null}
          {blockSuccess ? (
            <Alert severity="success" onClose={onDismissBlockSuccess} sx={{ mb: 1.5 }}>
              {t("moderation.blockSuccess")}
            </Alert>
          ) : null}
          {blockSuccess && blockUpcomingAcceptedWarning ? (
            <Alert severity="warning" sx={{ mb: 1.5 }}>
              {t("moderation.blockUpcomingAcceptedWarning")}
            </Alert>
          ) : null}
          <Stack direction="row" spacing={1.5} alignItems="center" flexWrap="wrap" useFlexGap>
            <Button
              size="small"
              variant="text"
              color="error"
              startIcon={<FlagIcon fontSize="small" />}
              onClick={onOpenReport}
            >
              {t("moderation.reportButton")}
            </Button>
            {ad.userId ? (
              <Button
                size="small"
                variant="text"
                color="error"
                startIcon={<BlockIcon fontSize="small" />}
                onClick={onOpenBlock}
              >
                {t("moderation.blockButton")}
              </Button>
            ) : null}
          </Stack>
        </Box>
      ) : null}

      {ad.id && jwt ? (
        <>
          <Divider />
          <RideMatchingSection
            key={ad.id}
            type={type}
            adId={ad.id}
            adOwnerUserId={ad.userId}
            adOwnerName={posterName || null}
            isOwner={Boolean(ad.isOwner)}
            isExpired={isExpired}
            routeLabel={
              ad.startLocation?.city && ad.destinationLocation?.city
                ? `${ad.startLocation.city} → ${ad.destinationLocation.city}`
                : undefined
            }
            defaultCount={count}
            remainingSeats={remainingSeatCount}
            defaultPrice={ad.price ?? 0}
            startAt={ad.startAt}
            routeInfo={matchRouteInfo}
            instantBookEnabled={instantBookEnabled}
            instantBookMinRating={instantBookMinRating}
            instantBookEligible={instantBookEligible}
            instantBookIneligibleReason={instantBookIneligibleReason}
            startLocation={ad.startLocation}
            destinationLocation={ad.destinationLocation}
            stopLocations={offerStops}
            legRemainingSeatCounts={legRemainingSeatCounts}
            selectedPickupStopId={selectedPickupStopId}
            selectedDropoffStopId={selectedDropoffStopId}
            formOpenTrigger={timelineTrigger}
            isOnWaitlist={offerModel?.isOnWaitlist ?? false}
            waitlistCount={offerModel?.waitlistCount ?? 0}
            waitlistRequestedSeats={offerModel?.waitlistRequestedSeats ?? null}
            jwt={jwt}
            onMatchesChanged={onMatchesChanged}
            onActiveMatchCountChange={onActiveMatchCountChange}
          />
        </>
      ) : ad.id ? (
        <>
          <Divider />
          <Box sx={{ mt: 1 }}>
            <Typography variant="h6" gutterBottom>
              {isNeed ? t("matching.nonOwnerOfferHeading") : t("matching.nonOwnerRequestHeading")}
            </Typography>
            <Alert severity="info" sx={{ mb: 2 }}>
              {isNeed ? t("matching.signInToOfferHint") : t("matching.signInToRequestHint")}
            </Alert>
            <Button
              variant="contained"
              color={isNeed ? "primary" : "info"}
              component={RouterLink}
              to="/identity/login"
              state={{ from: location }}
            >
              {isNeed ? t("matching.signInToOffer") : t("matching.signInToRequest")}
            </Button>
          </Box>
        </>
      ) : null}
    </Stack>
  );
};

export default AdDetailView;
