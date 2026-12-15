import DirectionsCarIcon from "@mui/icons-material/DirectionsCarOutlined";
import PersonIcon from "@mui/icons-material/PersonOutline";
import RouteIcon from "@mui/icons-material/RouteOutlined";
import ScheduleIcon from "@mui/icons-material/ScheduleOutlined";
import VerifiedUserIcon from "@mui/icons-material/VerifiedUserOutlined";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CardHeader,
  Chip,
  Container,
  Divider,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { lazy, Suspense, useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useParams } from "react-router-dom";
import type { PublicTripShareModel } from "../../api/types";
import { getMatchStatusBadge } from "../../components/ads/MatchCard";
import { formatVehicleTitle } from "../../helpers/adWizardHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { TripShareService } from "../../services/TripShareService";

const LiveDriverMap = lazy(() => import("../../components/map/LiveDriverMap"));
const LIVE_LOCATION_POLL_MS = 15_000;

const PublicTripShare = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { token } = useParams<{ token: string }>();

  const [trip, setTrip] = useState<PublicTripShareModel | null>(null);
  const [loading, setLoading] = useState(true);
  const [notFound, setNotFound] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);

  const loadTrip = useCallback(async () => {
    if (!token) {
      setLoading(false);
      setNotFound(true);
      return;
    }

    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setNotFound(false);
    setLoadError(null);

    const res = await TripShareService.getByToken(token, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }

    if (res.ok && res.data) {
      setTrip(res.data);
    } else if (res.statusCode === 404) {
      setNotFound(true);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || t("trips.publicLoadFailed"));
    }
    setLoading(false);
  }, [t, token]);

  useEffect(() => {
    void loadTrip();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadTrip]);

  const shouldPollLiveLocation =
    Boolean(token) &&
    !loading &&
    !notFound &&
    trip?.status === "Accepted" &&
    (!trip.expiresAtUtc || Date.parse(trip.expiresAtUtc) > Date.now());

  useEffect(() => {
    if (!shouldPollLiveLocation || !token) {
      return;
    }

    const pollController = new AbortController();
    const intervalId = window.setInterval(async () => {
      if (pollController.signal.aborted) {
        return;
      }
      const res = await TripShareService.getByToken(token, pollController.signal);
      if (pollController.signal.aborted || res.aborted) {
        return;
      }
      if (res.ok && res.data) {
        setTrip(res.data);
      } else if (res.statusCode === 404) {
        setNotFound(true);
      }
    }, LIVE_LOCATION_POLL_MS);

    return () => {
      pollController.abort();
      window.clearInterval(intervalId);
    };
  }, [shouldPollLiveLocation, token]);

  const statusBadge = trip ? getMatchStatusBadge(trip.status, t) : null;
  const vehicleTitle = trip
    ? formatVehicleTitle({
        color: trip.vehicleColor,
        make: trip.vehicleMake,
        model: trip.vehicleModel,
      })
    : "";
  const normalizedOrigin = trip?.originCity.trim() ?? "";
  const normalizedDestination = trip?.destinationCity.trim() ?? "";
  const resolvedPickupCity = trip?.pickupCity?.trim() || normalizedOrigin;
  const resolvedDropoffCity = trip?.dropoffCity?.trim() || normalizedDestination;
  const hasBookedSegment =
    Boolean(trip) &&
    ((Boolean(resolvedPickupCity) && resolvedPickupCity !== normalizedOrigin) ||
      (Boolean(resolvedDropoffCity) && resolvedDropoffCity !== normalizedDestination));
  const parsedStartMs = trip ? Date.parse(trip.startAt) : Number.NaN;
  const parsedPickupEtaMs = trip?.estimatedPickupAt
    ? Date.parse(trip.estimatedPickupAt)
    : Number.NaN;
  const hasDistinctPickupEta =
    Number.isFinite(parsedPickupEtaMs) &&
    (!Number.isFinite(parsedStartMs) || parsedPickupEtaMs !== parsedStartMs);
  const showEstimatedPickup =
    Boolean(trip?.estimatedPickupAt) && (hasBookedSegment || hasDistinctPickupEta);

  return (
    <Container maxWidth="sm" sx={{ my: 4 }}>
      {loading ? (
        <Card>
          <CardContent>
            <Stack spacing={2}>
              <Skeleton variant="text" height={36} width="70%" />
              <Skeleton variant="rounded" height={88} />
              <Skeleton variant="rounded" height={72} />
            </Stack>
          </CardContent>
        </Card>
      ) : notFound ? (
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Alert severity="warning">{t("trips.publicUnavailable")}</Alert>
              <Typography variant="body2" color="text.secondary">
                {t("trips.publicUnavailableHint")}
              </Typography>
              <Box>
                <Button component={RouterLink} to="/" variant="contained" size="small">
                  {t("nav.home")}
                </Button>
              </Box>
            </Stack>
          </CardContent>
        </Card>
      ) : loadError !== null || !trip ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadTrip()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError || t("trips.publicLoadFailed")}
        </Alert>
      ) : (
        <Card>
          <CardHeader
            sx={{
              bgcolor: "primary.main",
              color: "primary.contrastText",
            }}
            avatar={<VerifiedUserIcon />}
            title={t("trips.publicTitle")}
            titleTypographyProps={{ component: "h1", variant: "h5" }}
            subheader={t("trips.publicSubtitle")}
            subheaderTypographyProps={{ color: "inherit" }}
            action={
              statusBadge ? (
                <Chip
                  label={statusBadge.label}
                  color={statusBadge.color}
                  size="small"
                  sx={{ mt: 1, mr: 1 }}
                />
              ) : null
            }
          />
          <CardContent>
            <Stack spacing={2.5}>
              <Stack direction="row" spacing={1.5} alignItems="flex-start">
                <RouteIcon color="primary" sx={{ mt: 0.25 }} />
                <Box>
                  <Typography variant="subtitle2" color="text.secondary">
                    {t("trips.publicRouteLabel")}
                  </Typography>
                  <Typography variant="h6">
                    {trip.originCity} &rarr; {trip.destinationCity}
                  </Typography>
                  {hasBookedSegment ? (
                    <Typography variant="body2" color="info.main" fontWeight={600} sx={{ mt: 0.5 }}>
                      {t("trips.publicBookedSegment", {
                        from: resolvedPickupCity,
                        to: resolvedDropoffCity,
                      })}
                    </Typography>
                  ) : null}
                  {trip.stopCities && trip.stopCities.length > 0 ? (
                    <Stack
                      direction="row"
                      spacing={0.75}
                      flexWrap="wrap"
                      useFlexGap
                      sx={{ mt: 0.75 }}
                    >
                      {trip.stopCities.map((city, idx) => (
                        <Chip key={`${city}-${idx}`} label={city} size="small" variant="outlined" />
                      ))}
                    </Stack>
                  ) : null}
                </Box>
              </Stack>

              <Stack direction="row" spacing={1.5} alignItems="flex-start">
                <ScheduleIcon color="action" sx={{ mt: 0.25 }} />
                <Box>
                  <Typography variant="subtitle2" color="text.secondary">
                    {t("trips.publicDepartureLabel")}
                  </Typography>
                  <Typography variant="body1">
                    {ToTextHelper.dateToText(trip.startAt, lang)}
                  </Typography>
                  {showEstimatedPickup && trip.estimatedPickupAt ? (
                    <Box sx={{ mt: 1 }}>
                      <Typography variant="subtitle2" color="text.secondary">
                        {t("trips.publicEstimatedPickupLabel")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {ToTextHelper.dateToText(trip.estimatedPickupAt, lang)}
                      </Typography>
                    </Box>
                  ) : null}
                </Box>
              </Stack>

              <Divider />

              <Stack direction="row" spacing={1.5} alignItems="flex-start">
                <PersonIcon color="action" sx={{ mt: 0.25 }} />
                <Box>
                  <Typography variant="subtitle2" color="text.secondary">
                    {t("trips.publicDriverLabel")}
                  </Typography>
                  <Typography variant="body1">{trip.driverFirstName}</Typography>
                </Box>
              </Stack>

              {vehicleTitle || trip.vehiclePlate ? (
                <Stack direction="row" spacing={1.5} alignItems="flex-start">
                  <DirectionsCarIcon color="action" sx={{ mt: 0.25 }} />
                  <Box>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("trips.publicVehicleLabel")}
                    </Typography>
                    <Typography variant="body1">
                      {vehicleTitle || t("common.vehicle")}
                      {trip.vehiclePlate ? ` (${trip.vehiclePlate})` : ""}
                    </Typography>
                  </Box>
                </Stack>
              ) : null}

              {trip.status === "Accepted" && trip.liveLocation ? (
                <Suspense fallback={<Skeleton variant="rounded" height={220} />}>
                  <LiveDriverMap
                    liveLocation={trip.liveLocation}
                    driverLabel={trip.driverFirstName}
                  />
                </Suspense>
              ) : null}

              <Alert severity="info" variant="outlined">
                {t("trips.publicSafetyFooter", {
                  date: ToTextHelper.dateToText(trip.expiresAtUtc, lang),
                })}
              </Alert>
            </Stack>
          </CardContent>
        </Card>
      )}
    </Container>
  );
};

export default PublicTripShare;
