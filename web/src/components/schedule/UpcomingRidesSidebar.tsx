import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Divider,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useContext, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { ScheduleItemModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { isRideInProgress, prioritizeConfirmedRides } from "../../helpers/scheduleHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { TransportService } from "../../services/TransportService";

const UpcomingRidesSidebar = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [items, setItems] = useState<ScheduleItemModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    if (!auth.token) {
      setItems([]);
      setLoadError(null);
      setLoading(false);
      return;
    }

    const controller = new AbortController();
    const load = async () => {
      setLoading(true);
      setLoadError(null);
      const res = await TransportService.getSchedule(auth.token!, 1, 5, false, controller.signal);
      if (controller.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && res.data) {
        setItems(Array.isArray(res.data.items) ? res.data.items : []);
      } else {
        setLoadError(res.messages?.filter(Boolean).join(" ") || "");
      }
      setLoading(false);
    };

    void load();
    return () => {
      controller.abort();
    };
  }, [auth.token, reloadTick, connectivityRetryTick]);

  if (!auth.token) {
    return null;
  }

  return (
    <Box
      component="aside"
      aria-label={t("schedule.upcomingTitle")}
      sx={{ display: { xs: "none", lg: "block" } }}
    >
      <Card variant="outlined">
        <CardContent>
          <Typography variant="h6" gutterBottom>
            {t("schedule.upcomingTitle")}
          </Typography>
          <Divider sx={{ mb: 1.5 }} />

          {loading ? (
            <Stack spacing={1.5}>
              <Skeleton variant="rounded" height={48} />
              <Skeleton variant="rounded" height={48} />
            </Stack>
          ) : loadError !== null ? (
            serverUnreachable ? (
              <Typography variant="body2" color="text.secondary">
                {t("schedule.ridesLoadFailed")}
              </Typography>
            ) : (
              <Alert
                severity="error"
                action={
                  <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
                    {t("common.retry")}
                  </Button>
                }
              >
                {loadError || t("schedule.ridesLoadFailed")}
              </Alert>
            )
          ) : items.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              {t("schedule.noUpcomingRides")}
            </Typography>
          ) : (
            <Stack spacing={1.5}>
              {prioritizeConfirmedRides(items).map((item) => {
                const isPassenger = item.role === "Passenger";
                const detailPath =
                  item.targetAdType === "Need"
                    ? `/transportneeds/${item.targetAdId}`
                    : `/transportoffers/${item.targetAdId}`;
                return (
                  <Box
                    key={`${item.id}-${item.targetAdType}`}
                    sx={{
                      p: 1.25,
                      borderRadius: 1,
                      borderLeft: 4,
                      borderLeftColor: isPassenger ? "primary.main" : "info.main",
                      bgcolor: "action.hover",
                    }}
                  >
                    <Stack
                      direction="row"
                      justifyContent="space-between"
                      alignItems="center"
                      sx={{ mb: 0.5 }}
                    >
                      <Typography variant="body2" fontWeight={600}>
                        {item.originCity} &rarr; {item.destinationCity}
                      </Typography>
                      <Chip
                        label={
                          item.status === "Accepted"
                            ? t("common.status.accepted")
                            : item.status === "Submitted"
                              ? t("common.status.submitted")
                              : t("common.status.open")
                        }
                        size="small"
                        color={
                          item.status === "Accepted"
                            ? "success"
                            : item.status === "Submitted"
                              ? "info"
                              : "default"
                        }
                      />
                    </Stack>
                    <Typography variant="caption" color="text.secondary" display="block">
                      {item.startAt ? ToTextHelper.dateToText(item.startAt, lang) : "-"}
                    </Typography>
                    {isRideInProgress(item) ? (
                      <Chip
                        label={t("schedule.inProgress")}
                        size="small"
                        color="secondary"
                        variant="outlined"
                        sx={{ mt: 0.5 }}
                      />
                    ) : null}
                    <Button
                      component={RouterLink}
                      to={detailPath}
                      size="small"
                      sx={{ mt: 0.5, px: 0 }}
                    >
                      {t("common.view")}
                    </Button>
                  </Box>
                );
              })}
            </Stack>
          )}

          <Divider sx={{ my: 1.5 }} />
          <Button
            component={RouterLink}
            to="/my-schedule"
            variant="outlined"
            size="small"
            fullWidth
          >
            {t("schedule.viewFullSchedule")}
          </Button>
        </CardContent>
      </Card>
    </Box>
  );
};

export default UpcomingRidesSidebar;
