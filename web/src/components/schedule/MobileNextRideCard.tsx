import ChatIcon from "@mui/icons-material/ChatBubbleOutline";
import DirectionsCarIcon from "@mui/icons-material/DirectionsCarOutlined";
import PhoneIcon from "@mui/icons-material/PhoneOutlined";
import PlaceIcon from "@mui/icons-material/PlaceOutlined";
import ShareIcon from "@mui/icons-material/ShareOutlined";
import {
  Alert,
  Badge,
  Button,
  Card,
  CardContent,
  Chip,
  Link,
  Stack,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { ScheduleItemModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { formatMatchedStopLabel } from "../../helpers/multiStopHelpers";
import {
  formatScheduleVehicle,
  isRideInProgress,
  selectHighlightedRide,
} from "../../helpers/scheduleHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { TransportService } from "../../services/TransportService";
import { isMatchChatReadOnly } from "../ads/MatchCard";
import RideChatDrawer from "../chat/RideChatDrawer";
import TripShareDialog from "../trips/TripShareDialog";

const MobileNextRideCard = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, connectivityRetryTick = 0 } = useContext(AppContext);
  const [items, setItems] = useState<ScheduleItemModel[]>([]);
  const [reloadTick, setReloadTick] = useState(0);
  const [chatOpen, setChatOpen] = useState(false);
  const [shareOpen, setShareOpen] = useState(false);
  const [completing, setCompleting] = useState(false);
  const [completeError, setCompleteError] = useState<string | null>(null);
  const [completeSuccess, setCompleteSuccess] = useState(false);

  useEffect(() => {
    if (!auth.token) {
      setItems([]);
      return;
    }

    const controller = new AbortController();
    const load = async () => {
      const res = await TransportService.getSchedule(auth.token!, 1, 5, false, controller.signal);
      if (controller.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && res.data && Array.isArray(res.data.items)) {
        setItems(res.data.items);
      } else {
        setItems([]);
      }
    };

    void load();
    return () => {
      controller.abort();
    };
  }, [auth.token, connectivityRetryTick, reloadTick]);

  const nextRide = selectHighlightedRide(items);
  const nextRideId = nextRide?.id ?? null;

  const handleChatRead = useCallback((transportId: string) => {
    setItems((prev) =>
      prev.map((item) => (item.id === transportId ? { ...item, unreadMessageCount: 0 } : item))
    );
  }, []);

  if (!auth.token || !nextRide) {
    return null;
  }

  const handleConfirmComplete = async () => {
    if (!auth.token || !nextRideId) return;
    setCompleting(true);
    setCompleteError(null);
    setCompleteSuccess(false);
    const res = await TransportService.complete(nextRideId, auth.token);
    setCompleting(false);
    if (res.ok) {
      setCompleteSuccess(true);
      setReloadTick((n) => n + 1);
    } else {
      setCompleteError(res.messages?.filter(Boolean).join(" ") || t("matching.completeFailed"));
    }
  };

  const pendingDecisionCount = items.filter((item) => item.canDecide).length;
  const unreadMessagesCount = items.reduce((sum, item) => sum + (item.unreadMessageCount ?? 0), 0);
  const isPassenger = nextRide.role === "Passenger";
  const isAccepted = nextRide.status === "Accepted";
  const inProgress = isRideInProgress(nextRide);
  const routeLabel = `${nextRide.originCity} → ${nextRide.destinationCity}`;
  const detailPath =
    nextRide.targetAdType === "Need"
      ? `/transportneeds/${nextRide.targetAdId}`
      : `/transportoffers/${nextRide.targetAdId}`;
  const pickupPlace =
    formatMatchedStopLabel(nextRide.matchedPickupStop) || nextRide.originAddress?.trim() || "";
  const vehicleText = formatScheduleVehicle(nextRide);
  const rideUnreadCount = nextRide.unreadMessageCount ?? 0;
  const canChat = nextRide.status !== "Open" && Boolean(nextRideId);
  const counterpartName = nextRide.counterpartName?.trim() || "";
  const phoneNumber = nextRide.counterpartPhoneNumber?.trim() || "";

  return (
    <Stack spacing={1.5} sx={{ mb: 3 }}>
      {pendingDecisionCount > 0 || unreadMessagesCount > 0 ? (
        <Alert
          severity={pendingDecisionCount > 0 ? "warning" : "info"}
          action={
            <Button
              component={RouterLink}
              to={pendingDecisionCount > 0 ? "/my-schedule?tab=needsAction" : "/messages"}
              color="inherit"
              size="small"
            >
              {t("home.reviewPendingActions")}
            </Button>
          }
        >
          <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
            {pendingDecisionCount > 0 ? (
              <Typography variant="body2" fontWeight={600}>
                {t("home.pendingActionsStrip", { count: pendingDecisionCount })}
              </Typography>
            ) : null}
            {unreadMessagesCount > 0 ? (
              <Typography variant="body2">
                {t("home.unreadMessagesStrip", { count: unreadMessagesCount })}
              </Typography>
            ) : null}
          </Stack>
        </Alert>
      ) : null}
      {completeSuccess ? (
        <Alert severity="success" onClose={() => setCompleteSuccess(false)}>
          {t("matching.completeSuccess")}
        </Alert>
      ) : null}
      {completeError ? (
        <Alert severity="error" onClose={() => setCompleteError(null)}>
          {completeError}
        </Alert>
      ) : null}
      <Card
        variant="outlined"
        data-testid="mobile-next-ride-card"
        sx={{
          borderLeft: 4,
          borderLeftColor: isPassenger ? "primary.main" : "info.main",
        }}
      >
        <CardContent sx={{ py: 1.5, "&:last-child": { pb: 1.5 } }}>
          <Stack
            direction="row"
            justifyContent="space-between"
            alignItems="center"
            spacing={1}
            flexWrap="wrap"
            useFlexGap
            sx={{ mb: 0.75 }}
          >
            <Typography variant="subtitle2" color="text.secondary">
              {t("home.nextUpcomingRide")}
            </Typography>
            <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
              {inProgress ? (
                <Chip
                  label={t("schedule.inProgress")}
                  size="small"
                  color="secondary"
                  variant="outlined"
                />
              ) : null}
              <Chip
                label={
                  isAccepted
                    ? t("common.status.accepted")
                    : nextRide.status === "Submitted"
                      ? t("common.status.submitted")
                      : t("common.status.open")
                }
                size="small"
                color={
                  isAccepted ? "success" : nextRide.status === "Submitted" ? "info" : "default"
                }
              />
            </Stack>
          </Stack>
          <Typography variant="subtitle1" fontWeight={700} sx={{ overflowWrap: "anywhere" }}>
            {nextRide.originCity} &rarr; {nextRide.destinationCity}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {nextRide.estimatedPickupAt
              ? t("schedule.estimatedPickup", {
                  time: ToTextHelper.dateToText(nextRide.estimatedPickupAt, lang),
                })
              : nextRide.startAt
                ? ToTextHelper.dateToText(nextRide.startAt, lang)
                : "-"}
          </Typography>
          {pickupPlace ? (
            <Stack direction="row" spacing={0.5} alignItems="center" sx={{ mt: 0.5 }}>
              <PlaceIcon fontSize="inherit" color="action" />
              <Typography variant="body2" sx={{ overflowWrap: "anywhere" }}>
                {t("home.pickupPoint", { place: pickupPlace })}
              </Typography>
            </Stack>
          ) : null}
          {vehicleText ? (
            <Stack direction="row" spacing={0.5} alignItems="center" sx={{ mt: 0.5 }}>
              <DirectionsCarIcon fontSize="inherit" color="action" />
              <Typography variant="body2" sx={{ overflowWrap: "anywhere" }}>
                {vehicleText}
              </Typography>
            </Stack>
          ) : null}
          {counterpartName ? (
            <Stack
              direction="row"
              spacing={0.75}
              alignItems="center"
              flexWrap="wrap"
              useFlexGap
              sx={{ mt: 0.5 }}
            >
              <Typography variant="body2">
                {isPassenger
                  ? t("home.driverLabel", { name: counterpartName })
                  : t("home.passengerLabel", { name: counterpartName })}
              </Typography>
              {phoneNumber ? (
                <Stack direction="row" spacing={0.5} alignItems="center">
                  <PhoneIcon fontSize="inherit" color="action" />
                  <Link
                    href={`tel:${phoneNumber}`}
                    variant="body2"
                    underline="hover"
                    aria-label={t("home.callCounterpart", { name: counterpartName })}
                  >
                    {phoneNumber}
                  </Link>
                </Stack>
              ) : null}
            </Stack>
          ) : null}
          <Stack
            direction="row"
            spacing={1}
            alignItems="center"
            flexWrap="wrap"
            useFlexGap
            sx={{ mt: 1.25 }}
          >
            {nextRide.canComplete && nextRideId ? (
              <Button
                size="small"
                variant="contained"
                color="success"
                disabled={completing}
                onClick={() => void handleConfirmComplete()}
              >
                {t("matching.confirmComplete")}
              </Button>
            ) : null}
            {canChat ? (
              <Badge badgeContent={rideUnreadCount} color="error" max={99}>
                <Button
                  size="small"
                  variant="outlined"
                  startIcon={<ChatIcon fontSize="small" />}
                  aria-label={
                    rideUnreadCount > 0
                      ? `${t("chat.openChat")} (${t("chat.unreadAria", { count: rideUnreadCount })})`
                      : undefined
                  }
                  onClick={() => setChatOpen(true)}
                >
                  {t("chat.openChat")}
                </Button>
              </Badge>
            ) : null}
            {isAccepted && nextRideId ? (
              <Button
                size="small"
                variant="outlined"
                startIcon={<ShareIcon fontSize="small" />}
                onClick={() => setShareOpen(true)}
              >
                {t("trips.shareStatus")}
              </Button>
            ) : null}
            <Button
              component={RouterLink}
              to={detailPath}
              size="small"
              variant={nextRide.canComplete ? "outlined" : "contained"}
            >
              {t("common.view")}
            </Button>
            <Button component={RouterLink} to="/my-schedule" size="small" variant="text">
              {t("schedule.viewFullSchedule")}
            </Button>
          </Stack>
        </CardContent>
      </Card>
      {canChat ? (
        <RideChatDrawer
          open={chatOpen}
          transportId={nextRideId}
          counterpartUserId={nextRide.counterpartUserId}
          counterpartName={nextRide.counterpartName}
          subtitle={routeLabel}
          readOnly={isMatchChatReadOnly(nextRide.status)}
          jwt={auth.token}
          onClose={() => setChatOpen(false)}
          onMessagesRead={handleChatRead}
        />
      ) : null}
      {isAccepted && nextRideId ? (
        <TripShareDialog
          open={shareOpen}
          transportId={nextRideId}
          routeLabel={routeLabel}
          jwt={auth.token}
          onClose={() => setShareOpen(false)}
        />
      ) : null}
    </Stack>
  );
};

export default MobileNextRideCard;
