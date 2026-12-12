import { Alert, Button, Card, CardContent, Chip, Stack, Typography } from "@mui/material";
import { useContext, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { ScheduleItemModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { TransportService } from "../../services/TransportService";

const MobileNextRideCard = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, connectivityRetryTick = 0 } = useContext(AppContext);
  const [items, setItems] = useState<ScheduleItemModel[]>([]);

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
  }, [auth.token, connectivityRetryTick]);

  const nextRide = items[0] ?? null;
  if (!auth.token || !nextRide) {
    return null;
  }

  const pendingDecisionCount = items.filter((item) => item.canDecide).length;
  const unreadMessagesCount = items.reduce((sum, item) => sum + (item.unreadMessageCount ?? 0), 0);
  const isPassenger = nextRide.role === "Passenger";
  const detailPath =
    nextRide.targetAdType === "Need"
      ? `/transportneeds/${nextRide.targetAdId}`
      : `/transportoffers/${nextRide.targetAdId}`;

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
      <Card
        variant="outlined"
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
            sx={{ mb: 0.75 }}
          >
            <Typography variant="subtitle2" color="text.secondary">
              {t("home.nextUpcomingRide")}
            </Typography>
            <Chip
              label={
                nextRide.status === "Accepted"
                  ? t("common.status.accepted")
                  : nextRide.status === "Submitted"
                    ? t("common.status.submitted")
                    : t("common.status.open")
              }
              size="small"
              color={
                nextRide.status === "Accepted"
                  ? "success"
                  : nextRide.status === "Submitted"
                    ? "info"
                    : "default"
              }
            />
          </Stack>
          <Typography variant="subtitle1" fontWeight={700}>
            {nextRide.originCity} &rarr; {nextRide.destinationCity}
          </Typography>
          <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>
            {nextRide.startAt ? ToTextHelper.dateToText(nextRide.startAt, lang) : "-"}
          </Typography>
          <Stack direction="row" spacing={1} alignItems="center">
            <Button component={RouterLink} to={detailPath} size="small" variant="contained">
              {t("common.view")}
            </Button>
            <Button component={RouterLink} to="/my-schedule" size="small" variant="text">
              {t("schedule.viewFullSchedule")}
            </Button>
          </Stack>
        </CardContent>
      </Card>
    </Stack>
  );
};

export default MobileNextRideCard;
