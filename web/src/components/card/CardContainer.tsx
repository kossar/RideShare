import ArrowForwardRoundedIcon from "@mui/icons-material/ArrowForwardRounded";
import DirectionsCarRoundedIcon from "@mui/icons-material/DirectionsCarRounded";
import PersonSearchRoundedIcon from "@mui/icons-material/PersonSearchRounded";
import RouteRoundedIcon from "@mui/icons-material/RouteRounded";
import ScheduleRoundedIcon from "@mui/icons-material/ScheduleRounded";
import type { KeyboardEvent } from "react";
import { Box, Button, Card, CardContent, Chip, Divider, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { TransportAdListModel } from "../../api/types";
import { formatVehicleTitle } from "../../helpers/adWizardHelpers";
import { buildAdDetailPath } from "../../helpers/multiStopHelpers";
import {
  estimateRouteMetrics,
  formatDistanceKm,
  formatRouteDuration,
  hasValidRouteCoordinates,
} from "../../helpers/routeMetrics";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import UserAvatar from "../common/UserAvatar";
import RatingBadge from "../reviews/RatingBadge";
import ReliabilityBadges from "../reviews/ReliabilityBadges";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";
import InstantBookBadge from "../ads/InstantBookBadge";
import PaymentMethodChips from "../ads/PaymentMethodChips";
import RidePreferenceChips, { hasRidePreferences } from "../ads/RidePreferenceChips";

export type ITransportAdCardProps = {
  transportAd: TransportAdListModel;
  selected?: boolean;
  hovered?: boolean;
  onSelect?: () => void;
  onHoverStart?: () => void;
  onHoverEnd?: () => void;
};

const CardContainer = (props: ITransportAdCardProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const isNeed = Boolean(props.transportAd.isTransportNeed);
  const seatCount = props.transportAd.personSeatCount ?? 0;
  const remainingSeatCount = props.transportAd.remainingSeatCount;
  const legRemainingSeatCount = props.transportAd.legRemainingSeatCount;
  const effectiveRemainingSeats =
    typeof legRemainingSeatCount === "number" ? legRemainingSeatCount : remainingSeatCount;
  const hasRemaining = !isNeed && typeof effectiveRemainingSeats === "number";
  const isFull = hasRemaining && effectiveRemainingSeats <= 0;
  const accentColor = isNeed ? "primary.main" : "info.main";
  const accentContrast = isNeed ? "primary.contrastText" : "info.contrastText";

  const unit = t("common.seat", { count: seatCount });
  const adTitle = isNeed
    ? t("ads.card.needTitle", { count: seatCount, unit })
    : hasRemaining
      ? t("ads.card.offerRemainingTitle", { remaining: effectiveRemainingSeats, total: seatCount })
      : t("ads.card.offerTitle", { count: seatCount, unit });

  const matchedPickupCity = props.transportAd.matchedPickupStop?.city?.trim() || null;
  const matchedDropoffCity = props.transportAd.matchedDropoffStop?.city?.trim() || null;
  const hasMatchedSegment = !isNeed && Boolean(matchedPickupCity && matchedDropoffCity);
  const hasSegmentPrice =
    !isNeed &&
    typeof props.transportAd.segmentPrice === "number" &&
    props.transportAd.segmentPrice !== props.transportAd.price;
  const displayPrice =
    !isNeed && typeof props.transportAd.segmentPrice === "number"
      ? props.transportAd.segmentPrice
      : (props.transportAd.price ?? 0);

  const createdAtText = t("ads.card.createdAt", {
    date: props.transportAd.createdAt
      ? ToTextHelper.dateToText(props.transportAd.createdAt, lang)
      : "-",
  });

  const hasRouteCoords = hasValidRouteCoordinates(
    props.transportAd.startLatitude,
    props.transportAd.startLongitude,
    props.transportAd.destinationLatitude,
    props.transportAd.destinationLongitude
  );
  const routeEstimateText = hasRouteCoords
    ? (() => {
        const waypoints = [...(props.transportAd.stopLocations ?? [])]
          .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
          .filter(
            (s) =>
              typeof s.latitude === "number" &&
              typeof s.longitude === "number" &&
              Number.isFinite(s.latitude) &&
              Number.isFinite(s.longitude)
          )
          .map((s) => ({ latitude: s.latitude as number, longitude: s.longitude as number }));
        const metrics = estimateRouteMetrics(
          props.transportAd.startLatitude!,
          props.transportAd.startLongitude!,
          props.transportAd.destinationLatitude!,
          props.transportAd.destinationLongitude!,
          waypoints
        );
        return t("ads.card.routeEstimate", {
          distance: formatDistanceKm(metrics.estimatedDrivingKm),
          duration: formatRouteDuration(metrics.estimatedMinutes, t),
        });
      })()
    : null;

  const posterFirstName = props.transportAd.posterFirstName?.trim() || null;
  const vehicleLabel = !isNeed
    ? formatVehicleTitle({
        color: props.transportAd.vehicleColor,
        make: props.transportAd.vehicleMake,
        model: props.transportAd.vehicleModel,
      }) || null
    : null;

  const isSelectable = Boolean(props.onSelect);
  const selectRideAriaLabel = t("ads.card.selectRideAria", {
    from: props.transportAd.startLocationCity?.trim() || "-",
    to: props.transportAd.destinationLocationCity?.trim() || "-",
    price: displayPrice,
  });

  const handleCardKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (!props.onSelect || event.target !== event.currentTarget) {
      return;
    }
    if (event.key === "Enter" || event.key === " " || event.key === "Spacebar") {
      event.preventDefault();
      props.onSelect();
    }
  };

  return (
    <Card
      role={isSelectable ? "button" : undefined}
      tabIndex={isSelectable ? 0 : undefined}
      aria-pressed={isSelectable ? Boolean(props.selected) : undefined}
      aria-label={isSelectable ? selectRideAriaLabel : undefined}
      onClick={props.onSelect}
      onKeyDown={isSelectable ? handleCardKeyDown : undefined}
      onMouseEnter={props.onHoverStart}
      onMouseLeave={props.onHoverEnd}
      data-selected={props.selected ? "true" : undefined}
      sx={{
        my: 2,
        borderLeft: 5,
        borderLeftColor: accentColor,
        borderColor: props.selected || props.hovered ? accentColor : undefined,
        boxShadow: props.selected ? 4 : props.hovered ? 2 : undefined,
        cursor: isSelectable ? "pointer" : undefined,
        "&:hover": {
          borderColor: accentColor,
        },
        ...(isSelectable
          ? {
              "&:focus-visible": {
                outline: "2px solid",
                outlineColor: accentColor,
                outlineOffset: "2px",
              },
            }
          : {}),
      }}
    >
      <CardContent sx={{ p: { xs: 2, sm: 2.5 }, "&:last-child": { pb: { xs: 2, sm: 2.5 } } }}>
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "flex-start", sm: "center" }}
          spacing={1}
          sx={{ mb: 1.5 }}
        >
          <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
            <Chip
              icon={
                isNeed ? (
                  <PersonSearchRoundedIcon fontSize="small" />
                ) : (
                  <DirectionsCarRoundedIcon fontSize="small" />
                )
              }
              label={adTitle}
              size="small"
              sx={{
                bgcolor: accentColor,
                color: accentContrast,
                "& .MuiChip-icon": { color: "inherit" },
              }}
            />
            {!isNeed && props.transportAd.instantBookEnabled ? (
              <InstantBookBadge size="small" />
            ) : null}
            {isFull ? <Chip label={t("ads.card.full")} size="small" color="error" /> : null}
            <RatingBadge
              averageRating={props.transportAd.posterAverageRating}
              reviewCount={props.transportAd.posterReviewCount}
            />
            <VerifiedEmailBadge verified={props.transportAd.posterEmailConfirmed} />
          </Stack>
          <Typography variant="caption" color="text.secondary">
            {createdAtText}
          </Typography>
        </Stack>

        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems={{ xs: "stretch", sm: "center" }}
          spacing={2}
        >
          <Box sx={{ minWidth: 0 }}>
            <Stack direction="row" alignItems="center" spacing={1} flexWrap="wrap" sx={{ mb: 1 }}>
              <Typography variant="h6" component="p" fontWeight={700}>
                {props.transportAd.startLocationCity}
              </Typography>
              <ArrowForwardRoundedIcon fontSize="small" color="action" aria-hidden="true" />
              <Typography variant="h6" component="p" fontWeight={700}>
                {props.transportAd.destinationLocationCity}
              </Typography>
            </Stack>

            <Stack direction="row" alignItems="center" spacing={0.75} color="text.secondary">
              <ScheduleRoundedIcon fontSize="small" aria-hidden="true" />
              <Typography variant="body2" color="text.secondary">
                <strong>{t("ads.card.startAt")}</strong>{" "}
                {props.transportAd.startAt
                  ? ToTextHelper.dateToText(props.transportAd.startAt, lang)
                  : "-"}
              </Typography>
            </Stack>

            {routeEstimateText ? (
              <Stack
                direction="row"
                alignItems="center"
                spacing={0.75}
                color="text.secondary"
                sx={{ mt: 0.5 }}
              >
                <RouteRoundedIcon fontSize="small" aria-hidden="true" />
                <Typography variant="body2" color="text.secondary">
                  {routeEstimateText}
                </Typography>
              </Stack>
            ) : null}

            {hasMatchedSegment ? (
              <Stack
                direction="row"
                spacing={1}
                alignItems="center"
                flexWrap="wrap"
                useFlexGap
                sx={{ mt: 0.75 }}
              >
                <Chip
                  size="small"
                  color="info"
                  variant="outlined"
                  label={t("ads.card.matchedSegment", {
                    from: matchedPickupCity,
                    to: matchedDropoffCity,
                  })}
                />
                {props.transportAd.estimatedPickupAt ? (
                  <Typography variant="caption" color="text.secondary">
                    {t("ads.card.estimatedPickup", {
                      time: ToTextHelper.dateToText(props.transportAd.estimatedPickupAt, lang),
                    })}
                  </Typography>
                ) : null}
                {typeof legRemainingSeatCount === "number" &&
                legRemainingSeatCount !== remainingSeatCount ? (
                  <Chip
                    size="small"
                    variant="outlined"
                    color={legRemainingSeatCount > 0 ? "success" : "error"}
                    label={t("ads.card.legSeatsRemaining", {
                      remaining: legRemainingSeatCount,
                      total: seatCount,
                    })}
                  />
                ) : null}
              </Stack>
            ) : null}

            {posterFirstName || vehicleLabel ? (
              <Stack
                direction="row"
                alignItems="center"
                spacing={1.5}
                flexWrap="wrap"
                useFlexGap
                color="text.secondary"
                sx={{ mt: 0.75 }}
              >
                {posterFirstName ? (
                  <Stack direction="row" alignItems="center" spacing={0.75}>
                    <UserAvatar
                      firstName={posterFirstName}
                      avatarUrl={props.transportAd.posterAvatarUrl}
                      size={24}
                    />
                    <Typography variant="body2" color="text.secondary">
                      {posterFirstName}
                    </Typography>
                  </Stack>
                ) : null}
                {vehicleLabel ? (
                  <Stack direction="row" alignItems="center" spacing={0.5}>
                    <DirectionsCarRoundedIcon fontSize="small" aria-hidden="true" />
                    <Typography variant="body2" color="text.secondary">
                      {vehicleLabel}
                    </Typography>
                  </Stack>
                ) : null}
              </Stack>
            ) : null}

            {!isNeed && (props.transportAd.acceptedPaymentMethods?.length ?? 0) > 0 ? (
              <Box sx={{ mt: 0.75 }}>
                <PaymentMethodChips
                  methods={props.transportAd.acceptedPaymentMethods}
                  size="small"
                />
              </Box>
            ) : null}

            {hasRidePreferences(props.transportAd) ? (
              <Box sx={{ mt: 1 }}>
                <RidePreferenceChips preferences={props.transportAd} size="small" />
              </Box>
            ) : null}

            <Box sx={{ mt: 0.75 }}>
              <ReliabilityBadges
                driverCompletedRidesCount={props.transportAd.driverCompletedRidesCount}
                passengerCompletedRidesCount={props.transportAd.passengerCompletedRidesCount}
                acceptedCancellationCount={props.transportAd.acceptedCancellationCount}
                lateCancellationCount={props.transportAd.lateCancellationCount}
                reliableCompletionRatePercent={props.transportAd.reliableCompletionRatePercent}
                medianResponseMinutes={props.transportAd.medianResponseMinutes}
              />
            </Box>
          </Box>

          <Divider flexItem orientation="vertical" sx={{ display: { xs: "none", sm: "block" } }} />

          <Stack
            direction={{ xs: "row", sm: "column" }}
            justifyContent="space-between"
            alignItems={{ xs: "center", sm: "flex-end" }}
            spacing={1}
            sx={{ flexShrink: 0 }}
          >
            <Box textAlign={{ xs: "left", sm: "right" }}>
              <Typography variant="caption" color="text.secondary" display="block">
                {isNeed ? t("ads.card.price") : t("ads.card.pricePerSeat")}
              </Typography>
              <Typography variant="h5" component="p" fontWeight={800} color={accentColor}>
                {displayPrice} €
              </Typography>
              {hasSegmentPrice ? (
                <Typography variant="caption" color="text.secondary" display="block">
                  {t("ads.card.fullRoutePriceHint", { price: props.transportAd.price ?? 0 })}
                </Typography>
              ) : null}
            </Box>

            <Button
              title={t("common.view")}
              variant="contained"
              color={isNeed ? "primary" : "info"}
              size="medium"
              component={RouterLink}
              to={buildAdDetailPath(props.transportAd)}
              onClick={(e) => e.stopPropagation()}
              onKeyDown={(e) => e.stopPropagation()}
              sx={{ px: 3 }}
            >
              {t("common.view")}
            </Button>
          </Stack>
        </Stack>
      </CardContent>
    </Card>
  );
};

export default CardContainer;
