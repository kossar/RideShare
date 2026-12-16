import ChatIcon from "@mui/icons-material/ChatBubbleOutline";
import EditIcon from "@mui/icons-material/EditOutlined";
import FlagIcon from "@mui/icons-material/FlagOutlined";
import ScheduleIcon from "@mui/icons-material/ScheduleOutlined";
import ShareIcon from "@mui/icons-material/ShareOutlined";
import StarIcon from "@mui/icons-material/StarRounded";
import {
  Alert,
  Badge,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Link,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import type { TFunction } from "i18next";
import { lazy, Suspense } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { TransportMatchModel } from "../../api/types";
import { formatMatchedStopLabel } from "../../helpers/multiStopHelpers";
import { formatVehicleTitle } from "../../helpers/adWizardHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import UserAvatar from "../common/UserAvatar";
import type { LiveMapEndpoint } from "../map/LiveDriverMap";
import CoTravelerBadge from "../reviews/CoTravelerBadge";
import RatingBadge, { RoleRatingBadge } from "../reviews/RatingBadge";
import ReliabilityBadges from "../reviews/ReliabilityBadges";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";
import AddToCalendarMenu from "../trips/AddToCalendarMenu";
import PaymentMethodChips from "./PaymentMethodChips";
import RideCheckInControls, { type CheckInActionStatus } from "./RideCheckInControls";

const LiveDriverMap = lazy(() => import("../map/LiveDriverMap"));

export interface MatchRouteInfo {
  originCity: string;
  originAddress?: string | null;
  destinationCity: string;
  destinationAddress?: string | null;
  startAt?: string | null;
  estimatedMinutes?: number | null;
  deepLinkPath?: string | null;
}

function formatPerSeatUnit(totalPrice: number, seats: number): number {
  return Math.round((totalPrice / seats) * 100) / 100;
}

export interface ChatTarget {
  transportId: string;
  counterpartUserId?: string | null;
  counterpartName?: string | null;
  readOnly: boolean;
}

export function getMatchStatusBadge(
  status: string | null | undefined,
  t: TFunction
): {
  label: string;
  color: "default" | "info" | "success" | "error" | "warning";
} {
  switch (status) {
    case "Submitted":
      return { label: t("common.status.submitted"), color: "info" };
    case "Accepted":
      return { label: t("common.status.accepted"), color: "success" };
    case "Denied":
      return { label: t("common.status.denied"), color: "error" };
    case "Cancelled":
      return { label: t("common.status.cancelled"), color: "warning" };
    case "Completed":
      return { label: t("common.status.completed"), color: "default" };
    case "NoShow":
      return { label: t("common.status.noShow"), color: "error" };
    case "Expired":
      return { label: t("common.status.expired"), color: "warning" };
    default:
      return { label: status ?? "-", color: "default" };
  }
}

export function isMatchChatReadOnly(status?: string | null): boolean {
  return (
    status === "Denied" || status === "Cancelled" || status === "Expired" || status === "NoShow"
  );
}

export interface DecisionDeadlineChipProps {
  status?: string | null;
  decisionCutoffAtUtc?: string | null;
  canDecide?: boolean;
}

export const DecisionDeadlineChip = ({
  status,
  decisionCutoffAtUtc,
  canDecide = false,
}: DecisionDeadlineChipProps) => {
  const { t, i18n } = useTranslation();
  if (status !== "Submitted" || !decisionCutoffAtUtc) {
    return null;
  }

  const cutoffMs = new Date(decisionCutoffAtUtc).getTime();
  if (Number.isNaN(cutoffMs)) {
    return null;
  }

  const lang = normalizeLanguage(i18n.language);
  const time = ToTextHelper.dateToText(decisionCutoffAtUtc, lang);
  const isPast = cutoffMs <= Date.now();
  const label = isPast
    ? t("matching.decisionDeadlinePassed", { time })
    : canDecide
      ? t("matching.respondBy", { time })
      : t("matching.expiresAt", { time });

  return (
    <Chip
      size="small"
      variant="outlined"
      color={isPast ? "error" : "warning"}
      icon={<ScheduleIcon fontSize="small" />}
      label={label}
      sx={{ maxWidth: "100%", height: "auto", "& .MuiChip-label": { whiteSpace: "normal" } }}
    />
  );
};

export interface ReportUserTarget {
  userId: string;
  userName?: string | null;
}

export interface MatchCardProps {
  match: TransportMatchModel;
  isNeed: boolean;
  isBusy: boolean;
  jwt?: string;
  routeInfo?: MatchRouteInfo;
  startLocation?: LiveMapEndpoint | null;
  destinationLocation?: LiveMapEndpoint | null;
  onOpenChat: (target: ChatTarget) => void;
  onDecision: (matchId: string, action: "accept" | "decline") => void;
  onRequestCancel: (matchId: string) => void;
  onComplete?: (matchId: string) => void;
  onReportNoShow?: (matchId: string) => void;
  onDisputeNoShow?: (matchId: string) => void;
  onReview?: (match: TransportMatchModel) => void;
  onReportUser?: (target: ReportUserTarget) => void;
  onShareTrip?: (matchId: string) => void;
  onCheckIn?: (
    matchId: string,
    status: CheckInActionStatus,
    delayMinutes?: number | null
  ) => Promise<void> | void;
}

export const MatchCard = ({
  match,
  isNeed,
  isBusy,
  jwt,
  routeInfo,
  startLocation,
  destinationLocation,
  onOpenChat,
  onDecision,
  onRequestCancel,
  onComplete,
  onReportNoShow,
  onDisputeNoShow,
  onReview,
  onReportUser,
  onShareTrip,
  onCheckIn,
}: MatchCardProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const badge = getMatchStatusBadge(match.status, t);
  const pickupLabel = formatMatchedStopLabel(match.matchedPickupStop);
  const dropoffLabel = formatMatchedStopLabel(match.matchedDropoffStop);
  const hasSegmentDetails = !isNeed && Boolean(pickupLabel || dropoffLabel);
  const submitterName = match.submitter
    ? [match.submitter.firstName, match.submitter.lastName].filter(Boolean).join(" ") || null
    : null;
  const isContactUnlocked = Boolean(
    match.contactUnlocked ||
    match.submitter?.contactUnlocked ||
    match.status === "Accepted" ||
    match.status === "Completed"
  );

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1 }}
        >
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            {match.submitter ? (
              <UserAvatar
                firstName={match.submitter.firstName}
                lastName={match.submitter.lastName}
                avatarUrl={match.submitter.avatarUrl}
                size={32}
              />
            ) : null}
            <Typography variant="subtitle1" fontWeight={600}>
              {match.submitterUserId && submitterName ? (
                <Link
                  component={RouterLink}
                  to={`/users/${match.submitterUserId}`}
                  underline="hover"
                >
                  {submitterName}
                </Link>
              ) : (
                submitterName || t("common.user")
              )}
            </Typography>
            {match.submitter ? (
              <>
                <RatingBadge
                  averageRating={match.submitter.averageRating}
                  reviewCount={match.submitter.reviewCount}
                />
                <RoleRatingBadge
                  reviewRole={isNeed ? "Driver" : "Passenger"}
                  overallReviewCount={match.submitter.reviewCount}
                  driverAverageRating={match.submitter.driverAverageRating}
                  driverReviewCount={match.submitter.driverReviewCount}
                  passengerAverageRating={match.submitter.passengerAverageRating}
                  passengerReviewCount={match.submitter.passengerReviewCount}
                />
                <VerifiedEmailBadge verified={match.submitter.emailConfirmed} />
                <CoTravelerBadge count={match.priorCompletedRidesWithViewer} />
              </>
            ) : null}
          </Stack>
          <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
            <DecisionDeadlineChip
              status={match.status}
              decisionCutoffAtUtc={match.decisionCutoffAtUtc}
              canDecide={match.canDecide}
            />
            <Chip label={badge.label} color={badge.color} size="small" />
          </Stack>
        </Stack>

        <Stack spacing={0.5} sx={{ mb: 1.5 }}>
          {match.submitter ? (
            <Box sx={{ mb: 0.5 }}>
              <ReliabilityBadges
                driverCompletedRidesCount={match.submitter.driverCompletedRidesCount}
                passengerCompletedRidesCount={match.submitter.passengerCompletedRidesCount}
                acceptedCancellationCount={match.submitter.acceptedCancellationCount}
                lateCancellationCount={match.submitter.lateCancellationCount}
                reliableCompletionRatePercent={match.submitter.reliableCompletionRatePercent}
                medianResponseMinutes={match.submitter.medianResponseMinutes}
              />
            </Box>
          ) : null}
          {isContactUnlocked && match.submitter?.email ? (
            <Typography variant="body2">
              <strong>{t("auth.email")}:</strong>{" "}
              <Link href={`mailto:${match.submitter.email}`}>{match.submitter.email}</Link>
            </Typography>
          ) : null}
          {isContactUnlocked && match.submitter?.phoneNumber ? (
            <Typography variant="body2">
              <strong>{t("auth.phone")}:</strong>{" "}
              <Link href={`tel:${match.submitter.phoneNumber}`}>{match.submitter.phoneNumber}</Link>
            </Typography>
          ) : null}
          <Typography variant="body2">
            <strong>
              {isNeed ? t("matching.availableSeatsLabel") : t("matching.requestedSeatsLabel")}
            </strong>{" "}
            {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
            <strong>{isNeed ? `${t("ads.fields.price")}:` : t("matching.totalPriceLabel")}</strong>{" "}
            {match.price ?? 0} €
            {!isNeed && (match.personCount ?? 0) > 1 && (match.price ?? 0) > 0
              ? ` ${t("matching.perSeatBreakdown", {
                  price: formatPerSeatUnit(match.price ?? 0, match.personCount ?? 1),
                })}`
              : null}
          </Typography>
          {hasSegmentDetails ? (
            <Typography variant="body2">
              <strong>{t("matching.segmentLabel")}</strong> {pickupLabel || "-"} &rarr;{" "}
              {dropoffLabel || "-"}
              {match.estimatedPickupAt ? (
                <>
                  {" "}
                  &bull; <strong>{t("matching.estimatedPickupLabel")}</strong>{" "}
                  {ToTextHelper.dateToText(match.estimatedPickupAt, lang)}
                </>
              ) : null}
            </Typography>
          ) : null}
          {!isNeed && match.canDecide && typeof match.legRemainingSeatCount === "number" ? (
            <Typography
              variant="body2"
              color={
                match.legRemainingSeatCount < (match.personCount ?? 1)
                  ? "error.main"
                  : "text.secondary"
              }
            >
              <strong>{t("matching.legSeatsLeftLabel")}</strong> {match.legRemainingSeatCount}
            </Typography>
          ) : null}
          {isNeed && match.vehicle ? (
            <Typography variant="body2">
              <strong>{t("ads.fields.vehicle")}:</strong>{" "}
              {formatVehicleTitle(match.vehicle) || t("common.vehicle")}
              {isContactUnlocked && match.vehicle.number ? ` (${match.vehicle.number})` : ""}
            </Typography>
          ) : null}
          {(match.acceptedPaymentMethods?.length ?? 0) > 0 ? (
            <Box sx={{ pt: 0.25 }}>
              <PaymentMethodChips methods={match.acceptedPaymentMethods} size="small" />
            </Box>
          ) : null}
          {isContactUnlocked && match.paymentInstructions ? (
            <Alert severity="info" variant="outlined" sx={{ mt: 0.5 }}>
              <Typography variant="body2">
                <strong>{t("ads.payment.instructionsTitle")}</strong> {match.paymentInstructions}
              </Typography>
            </Alert>
          ) : null}
          {match.description ? (
            <Typography variant="body2" color="text.secondary">
              {match.description}
            </Typography>
          ) : null}
          {!isContactUnlocked && match.status === "Submitted" ? (
            <Alert severity="info" sx={{ mt: 0.5 }}>
              {t("matching.contactPrivacyNotice")}
            </Alert>
          ) : null}
          {match.status === "Cancelled" && match.cancellationReason ? (
            <Typography variant="body2" color="text.secondary">
              <strong>{t("matching.cancellationReasonLabel")}</strong> {match.cancellationReason}
            </Typography>
          ) : null}
          {match.status === "NoShow" && match.noShowReason ? (
            <Typography variant="body2" color="text.secondary">
              <strong>{t("matching.noShowNoteLabel")}</strong> {match.noShowReason}
            </Typography>
          ) : null}
          <RideCheckInControls
            transportId={match.id}
            status={match.status}
            canConfirmAttendance={match.canConfirmAttendance}
            canCheckIn={match.canCheckIn}
            ownCheckIn={isNeed ? match.passengerCheckIn : match.driverCheckIn}
            counterpartCheckIn={isNeed ? match.driverCheckIn : match.passengerCheckIn}
            counterpartRole={isNeed ? "Driver" : "Passenger"}
            disabled={isBusy}
            onCheckIn={onCheckIn}
          />
          {isNeed && match.status === "Accepted" && match.liveLocation ? (
            <Box sx={{ pt: 1 }}>
              <Suspense fallback={<Skeleton variant="rounded" height={200} />}>
                <LiveDriverMap
                  liveLocation={match.liveLocation}
                  driverLabel={submitterName}
                  pickupPoint={match.matchedPickupStop ?? startLocation ?? null}
                  dropoffPoint={match.matchedDropoffStop ?? destinationLocation ?? null}
                  compact
                />
              </Suspense>
            </Box>
          ) : null}
        </Stack>

        <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
          {match.id ? (
            <Badge badgeContent={match.unreadMessageCount ?? 0} color="error" max={99}>
              <Button
                size="small"
                variant="outlined"
                startIcon={<ChatIcon fontSize="small" />}
                aria-label={
                  (match.unreadMessageCount ?? 0) > 0
                    ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: itemUnreadCount(match.unreadMessageCount) })})`
                    : undefined
                }
                onClick={() =>
                  onOpenChat({
                    transportId: match.id!,
                    counterpartUserId: match.submitterUserId ?? null,
                    counterpartName: submitterName,
                    readOnly: isMatchChatReadOnly(match.status),
                  })
                }
              >
                {t("chat.openChat")}
              </Button>
            </Badge>
          ) : null}
          {match.canDecide && match.id ? (
            <>
              <Button
                size="small"
                variant="contained"
                color="success"
                disabled={isBusy}
                onClick={() => onDecision(match.id!, "accept")}
              >
                {t("matching.accept")}
              </Button>
              <Button
                size="small"
                variant="outlined"
                color="error"
                disabled={isBusy}
                onClick={() => onDecision(match.id!, "decline")}
              >
                {t("matching.decline")}
              </Button>
            </>
          ) : null}
          {match.status === "Accepted" && match.id && jwt && routeInfo?.startAt ? (
            <AddToCalendarMenu
              transportId={match.id}
              originCity={routeInfo.originCity}
              originAddress={routeInfo.originAddress}
              destinationCity={routeInfo.destinationCity}
              destinationAddress={routeInfo.destinationAddress}
              startAt={routeInfo.startAt}
              estimatedMinutes={routeInfo.estimatedMinutes}
              deepLinkPath={routeInfo.deepLinkPath}
              jwt={jwt}
            />
          ) : null}
          {match.status === "Accepted" && match.id && onShareTrip ? (
            <Button
              size="small"
              variant="outlined"
              startIcon={<ShareIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => onShareTrip(match.id!)}
            >
              {t("trips.shareStatus")}
            </Button>
          ) : null}
          {!match.canDecide && match.canCancel && match.id ? (
            <Button
              size="small"
              variant="outlined"
              color="warning"
              disabled={isBusy}
              onClick={() => onRequestCancel(match.id!)}
            >
              {t("common.cancel")}
            </Button>
          ) : null}
          {match.canComplete && onComplete && match.id ? (
            <Button
              size="small"
              variant="contained"
              color="success"
              disabled={isBusy}
              onClick={() => onComplete(match.id!)}
            >
              {t("matching.confirmComplete")}
            </Button>
          ) : null}
          {match.canReportNoShow && onReportNoShow && match.id ? (
            <Button
              size="small"
              variant="outlined"
              color="error"
              disabled={isBusy}
              onClick={() => onReportNoShow(match.id!)}
            >
              {t("matching.reportNoShow")}
            </Button>
          ) : null}
          {match.canDisputeNoShow && onDisputeNoShow && match.id ? (
            <Button
              size="small"
              variant="outlined"
              color="warning"
              disabled={isBusy}
              onClick={() => onDisputeNoShow(match.id!)}
            >
              {t("matching.disputeNoShow")}
            </Button>
          ) : match.hasDisputedNoShow ? (
            <Chip
              size="small"
              color="warning"
              variant="outlined"
              label={t("matching.noShowDisputedBadge")}
            />
          ) : null}
          {match.canReview && onReview && match.id ? (
            <Button
              size="small"
              variant="contained"
              color="warning"
              startIcon={<StarIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => onReview(match)}
            >
              {t("reviews.rateRide")}
            </Button>
          ) : match.hasReviewed ? (
            <Chip size="small" color="success" variant="outlined" label={t("reviews.reviewed")} />
          ) : null}
          {onReportUser && match.submitterUserId ? (
            <Button
              size="small"
              variant="outlined"
              color="error"
              startIcon={<FlagIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() =>
                onReportUser({
                  userId: match.submitterUserId!,
                  userName: submitterName,
                })
              }
            >
              {t("moderation.reportUserButton")}
            </Button>
          ) : null}
        </Stack>
      </CardContent>
    </Card>
  );
};

function itemUnreadCount(count?: number): number {
  return count ?? 0;
}

export interface ActiveUserMatchCardProps {
  match: TransportMatchModel;
  isNeed: boolean;
  isBusy: boolean;
  jwt?: string;
  routeInfo?: MatchRouteInfo;
  startLocation?: LiveMapEndpoint | null;
  destinationLocation?: LiveMapEndpoint | null;
  adOwnerUserId?: string;
  adOwnerName?: string | null;
  canEdit?: boolean;
  canRequestAgain?: boolean;
  onOpenChat: (target: ChatTarget) => void;
  onEdit?: () => void;
  onRequestCancel: (matchId: string) => void;
  onComplete?: (matchId: string) => void;
  onReportNoShow?: (matchId: string) => void;
  onDisputeNoShow?: (matchId: string) => void;
  onReview?: (match: TransportMatchModel) => void;
  onRequestAgain?: () => void;
  onReportUser?: (target: ReportUserTarget) => void;
  onShareTrip?: (matchId: string) => void;
  onCheckIn?: (
    matchId: string,
    status: CheckInActionStatus,
    delayMinutes?: number | null
  ) => Promise<void> | void;
}

export const ActiveUserMatchCard = ({
  match,
  isNeed,
  isBusy,
  jwt,
  routeInfo,
  startLocation,
  destinationLocation,
  adOwnerUserId,
  adOwnerName,
  canEdit = false,
  canRequestAgain = false,
  onOpenChat,
  onEdit,
  onRequestCancel,
  onComplete,
  onReportNoShow,
  onDisputeNoShow,
  onReview,
  onRequestAgain,
  onReportUser,
  onShareTrip,
  onCheckIn,
}: ActiveUserMatchCardProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const badge = getMatchStatusBadge(match.status, t);
  const pickupLabel = formatMatchedStopLabel(match.matchedPickupStop);
  const dropoffLabel = formatMatchedStopLabel(match.matchedDropoffStop);
  const hasSegmentDetails = !isNeed && Boolean(pickupLabel || dropoffLabel);

  return (
    <Card variant="outlined">
      <CardContent>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1 }}
        >
          <Typography variant="subtitle1">
            {isNeed ? t("matching.yourOffer") : t("matching.yourRequest")}
          </Typography>
          <Stack direction="row" spacing={0.75} alignItems="center" flexWrap="wrap" useFlexGap>
            <DecisionDeadlineChip
              status={match.status}
              decisionCutoffAtUtc={match.decisionCutoffAtUtc}
              canDecide={false}
            />
            <Chip label={badge.label} color={badge.color} size="small" />
          </Stack>
        </Stack>
        <Typography variant="body2" sx={{ mb: 1.5 }}>
          <strong>{isNeed ? t("matching.seatsLabel") : t("matching.peopleLabel")}</strong>{" "}
          {isNeed ? match.availableSeatCount : match.personCount} &bull;{" "}
          <strong>{isNeed ? `${t("ads.fields.price")}:` : t("matching.totalPriceLabel")}</strong>{" "}
          {match.price ?? 0} €
          {!isNeed && (match.personCount ?? 0) > 1 && (match.price ?? 0) > 0
            ? ` ${t("matching.perSeatBreakdown", {
                price: formatPerSeatUnit(match.price ?? 0, match.personCount ?? 1),
              })}`
            : null}
        </Typography>
        {hasSegmentDetails ? (
          <Typography variant="body2" sx={{ mb: 1.5 }}>
            <strong>{t("matching.segmentLabel")}</strong> {pickupLabel || "-"} &rarr;{" "}
            {dropoffLabel || "-"}
            {match.estimatedPickupAt ? (
              <>
                {" "}
                &bull; <strong>{t("matching.estimatedPickupLabel")}</strong>{" "}
                {ToTextHelper.dateToText(match.estimatedPickupAt, lang)}
              </>
            ) : null}
          </Typography>
        ) : null}
        {(match.acceptedPaymentMethods?.length ?? 0) > 0 ? (
          <Box sx={{ mb: 1 }}>
            <PaymentMethodChips methods={match.acceptedPaymentMethods} size="small" />
          </Box>
        ) : null}
        {(match.contactUnlocked ||
          match.submitter?.contactUnlocked ||
          match.status === "Accepted" ||
          match.status === "Completed") &&
        match.paymentInstructions ? (
          <Alert severity="info" variant="outlined" sx={{ mb: 1.5 }}>
            <Typography variant="body2">
              <strong>{t("ads.payment.instructionsTitle")}</strong> {match.paymentInstructions}
            </Typography>
          </Alert>
        ) : null}
        {match.description ? (
          <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
            {match.description}
          </Typography>
        ) : null}
        {!match.contactUnlocked && match.status === "Submitted" ? (
          <Alert severity="info" sx={{ mb: 1.5 }}>
            {t("matching.contactPrivacyNotice")}
          </Alert>
        ) : null}
        {match.status === "Cancelled" && match.cancellationReason ? (
          <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
            <strong>{t("matching.cancellationReasonLabel")}</strong> {match.cancellationReason}
          </Typography>
        ) : null}
        {match.status === "NoShow" && match.noShowReason ? (
          <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
            <strong>{t("matching.noShowNoteLabel")}</strong> {match.noShowReason}
          </Typography>
        ) : null}
        <Box sx={{ mb: 1.5 }}>
          <RideCheckInControls
            transportId={match.id}
            status={match.status}
            canConfirmAttendance={match.canConfirmAttendance}
            canCheckIn={match.canCheckIn}
            ownCheckIn={isNeed ? match.driverCheckIn : match.passengerCheckIn}
            counterpartCheckIn={isNeed ? match.passengerCheckIn : match.driverCheckIn}
            counterpartRole={isNeed ? "Passenger" : "Driver"}
            disabled={isBusy}
            onCheckIn={onCheckIn}
          />
        </Box>
        {match.status === "Accepted" && match.liveLocation ? (
          <Box sx={{ mb: 1.5 }}>
            <Suspense fallback={<Skeleton variant="rounded" height={200} />}>
              <LiveDriverMap
                liveLocation={match.liveLocation}
                driverLabel={!isNeed ? adOwnerName : undefined}
                pickupPoint={match.matchedPickupStop ?? startLocation ?? null}
                dropoffPoint={match.matchedDropoffStop ?? destinationLocation ?? null}
                compact
              />
            </Suspense>
          </Box>
        ) : null}
        <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
          {match.id ? (
            <Badge badgeContent={match.unreadMessageCount ?? 0} color="error" max={99}>
              <Button
                variant="outlined"
                size="small"
                startIcon={<ChatIcon fontSize="small" />}
                aria-label={
                  (match.unreadMessageCount ?? 0) > 0
                    ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: match.unreadMessageCount })})`
                    : undefined
                }
                onClick={() =>
                  onOpenChat({
                    transportId: match.id!,
                    counterpartUserId: adOwnerUserId ?? null,
                    counterpartName: adOwnerName ?? null,
                    readOnly: isMatchChatReadOnly(match.status),
                  })
                }
              >
                {t("chat.openChat")}
              </Button>
            </Badge>
          ) : null}
          {match.status === "Accepted" && match.id && jwt && routeInfo?.startAt ? (
            <AddToCalendarMenu
              transportId={match.id}
              originCity={routeInfo.originCity}
              originAddress={routeInfo.originAddress}
              destinationCity={routeInfo.destinationCity}
              destinationAddress={routeInfo.destinationAddress}
              startAt={routeInfo.startAt}
              estimatedMinutes={routeInfo.estimatedMinutes}
              deepLinkPath={routeInfo.deepLinkPath}
              jwt={jwt}
            />
          ) : null}
          {match.status === "Accepted" && match.id && onShareTrip ? (
            <Button
              size="small"
              variant="outlined"
              startIcon={<ShareIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => onShareTrip(match.id!)}
            >
              {t("trips.shareStatus")}
            </Button>
          ) : null}
          {canEdit && onEdit && match.id ? (
            <Button
              variant="outlined"
              size="small"
              startIcon={<EditIcon fontSize="small" />}
              disabled={isBusy}
              onClick={onEdit}
            >
              {t("matching.editRequest")}
            </Button>
          ) : null}
          {match.canCancel && match.id ? (
            <Button
              variant="outlined"
              color="error"
              size="small"
              disabled={isBusy}
              onClick={() => onRequestCancel(match.id!)}
            >
              {t("common.cancel")}
            </Button>
          ) : null}
          {match.canComplete && onComplete && match.id ? (
            <Button
              variant="contained"
              color="success"
              size="small"
              disabled={isBusy}
              onClick={() => onComplete(match.id!)}
            >
              {t("matching.confirmComplete")}
            </Button>
          ) : null}
          {match.canReportNoShow && onReportNoShow && match.id ? (
            <Button
              variant="outlined"
              color="error"
              size="small"
              disabled={isBusy}
              onClick={() => onReportNoShow(match.id!)}
            >
              {t("matching.reportNoShow")}
            </Button>
          ) : null}
          {match.canDisputeNoShow && onDisputeNoShow && match.id ? (
            <Button
              variant="outlined"
              color="warning"
              size="small"
              disabled={isBusy}
              onClick={() => onDisputeNoShow(match.id!)}
            >
              {t("matching.disputeNoShow")}
            </Button>
          ) : match.hasDisputedNoShow ? (
            <Chip
              size="small"
              color="warning"
              variant="outlined"
              label={t("matching.noShowDisputedBadge")}
            />
          ) : null}
          {match.canReview && onReview && match.id ? (
            <Button
              variant="contained"
              color="warning"
              size="small"
              startIcon={<StarIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() => onReview(match)}
            >
              {t("reviews.rateRide")}
            </Button>
          ) : match.hasReviewed ? (
            <Chip size="small" color="success" variant="outlined" label={t("reviews.reviewed")} />
          ) : null}
          {canRequestAgain && onRequestAgain ? (
            <Button variant="contained" size="small" disabled={isBusy} onClick={onRequestAgain}>
              {isNeed ? t("matching.offerAgain") : t("matching.requestAgain")}
            </Button>
          ) : null}
          {onReportUser && adOwnerUserId ? (
            <Button
              variant="outlined"
              color="error"
              size="small"
              startIcon={<FlagIcon fontSize="small" />}
              disabled={isBusy}
              onClick={() =>
                onReportUser({
                  userId: adOwnerUserId,
                  userName: adOwnerName ?? null,
                })
              }
            >
              {t("moderation.reportUserButton")}
            </Button>
          ) : null}
        </Stack>
      </CardContent>
    </Card>
  );
};
