import BlockIcon from "@mui/icons-material/BlockOutlined";
import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import FlagIcon from "@mui/icons-material/FlagOutlined";
import {
  Alert,
  Box,
  Button,
  Chip,
  Divider,
  Grid,
  Link,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { lazy, Suspense } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useLocation } from "react-router-dom";
import type {
  CreateUpdateLocationModel,
  TransportNeedModel,
  TransportOfferModel,
} from "../../api/types";
import { hasValidRouteCoordinates } from "../../helpers/routeMetrics";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import RatingBadge from "../reviews/RatingBadge";
import ReliabilityBadges from "../reviews/ReliabilityBadges";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";
import InstantBookBadge, { formatInstantBookGuardrailsSummary } from "./InstantBookBadge";
import RideMatchingSection from "./RideMatchingSection";
import RidePreferenceChips, { hasRidePreferences } from "./RidePreferenceChips";

const AdRoutePreview = lazy(() => import("../map/AdRoutePreview"));

function formatLocationLine(loc?: CreateUpdateLocationModel | null, includeAddress = true): string {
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
  const offerStops = !isNeed
    ? [...((ad as TransportOfferModel).stopLocations ?? [])].sort(
        (a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0)
      )
    : [];
  const remainingSeatCount = !isNeed ? (ad as TransportOfferModel).remainingSeatCount : undefined;
  const offerModel = !isNeed ? (ad as TransportOfferModel) : null;
  const instantBookEnabled = Boolean(offerModel?.instantBookEnabled);
  const instantBookVerifiedOnly = Boolean(offerModel?.instantBookVerifiedOnly);
  const instantBookMinRating = offerModel?.instantBookMinRating ?? null;
  const instantBookRules = instantBookEnabled
    ? formatInstantBookGuardrailsSummary(instantBookVerifiedOnly, instantBookMinRating, t)
    : "";
  const hasRemaining = !isNeed && typeof remainingSeatCount === "number";
  const hasRouteCoords = hasValidRouteCoordinates(
    ad.startLocation?.latitude,
    ad.startLocation?.longitude,
    ad.destinationLocation?.latitude,
    ad.destinationLocation?.longitude
  );
  const posterName = ad.poster
    ? [ad.poster.firstName, ad.poster.lastName].filter(Boolean).join(" ")
    : "";
  const isContactUnlocked = Boolean(ad.isOwner || ad.contactUnlocked || ad.poster?.contactUnlocked);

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
              {t("ads.stops.detailTitle")}
            </Typography>
            <Stack spacing={0.75}>
              {offerStops.map((stop, idx) => {
                const stopLabel = [isContactUnlocked ? stop.address : null, stop.city]
                  .filter(Boolean)
                  .join(", ");
                return (
                  <Stack
                    key={stop.id ?? `stop-${idx}`}
                    direction="row"
                    spacing={1}
                    alignItems="center"
                    flexWrap="wrap"
                    useFlexGap
                  >
                    <Typography variant="body2">
                      <strong>{idx + 1}.</strong> {stopLabel}
                    </Typography>
                    {typeof stop.estimatedOffsetMinutes === "number" ? (
                      <Chip
                        size="small"
                        variant="outlined"
                        label={t("ads.stops.offsetShort", { minutes: stop.estimatedOffsetMinutes })}
                      />
                    ) : null}
                  </Stack>
                );
              })}
            </Stack>
          </Grid>
        ) : null}

        <Grid item xs={12} sm={4}>
          <Typography variant="subtitle2" color="text.secondary">
            {t("ads.fields.startAt")}
          </Typography>
          <Typography variant="body1">
            {ad.startAt ? ToTextHelper.dateToText(ad.startAt, lang) : "-"}
          </Typography>
        </Grid>

        <Grid item xs={12} sm={4}>
          <Typography variant="subtitle2" color="text.secondary">
            {isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatsShort")}
          </Typography>
          <Typography variant="body1">
            {hasRemaining
              ? t("ads.card.seatsRemaining", { remaining: remainingSeatCount, total: count })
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
              : t("ads.fields.pricePerSeatValue", { price: ad.price ?? 0 })}
          </Typography>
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
              {[offerVehicle.make, offerVehicle.model].filter(Boolean).join(" ") ||
                t("common.vehicle")}
              {isContactUnlocked && offerVehicle.number ? ` (${offerVehicle.number})` : ""}
            </Typography>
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
              severity="success"
              variant="outlined"
              icon={<BoltRoundedIcon fontSize="small" />}
            >
              <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                <InstantBookBadge size="small" />
                <Typography variant="body2">{t("ads.instantBook.detailDescription")}</Typography>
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
              <Typography variant="body1">
                <strong>{t("ads.detail.name")}:</strong>{" "}
                {jwt && ad.userId && posterName ? (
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
              <VerifiedEmailBadge verified={ad.poster.emailConfirmed} />
            </Stack>
            <ReliabilityBadges
              driverCompletedRidesCount={ad.poster.driverCompletedRidesCount}
              passengerCompletedRidesCount={ad.poster.passengerCompletedRidesCount}
              acceptedCancellationCount={ad.poster.acceptedCancellationCount}
              lateCancellationCount={ad.poster.lateCancellationCount}
              reliableCompletionRatePercent={ad.poster.reliableCompletionRatePercent}
              medianResponseMinutes={ad.poster.medianResponseMinutes}
            />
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

      {ad.isOwner ? (
        <>
          <Divider />
          <Stack direction="row" spacing={2}>
            <Button
              variant="contained"
              color={isExpired ? "warning" : "primary"}
              onClick={onStartEdit}
            >
              {isExpired ? t("ads.detail.reschedule") : t("common.edit")}
            </Button>
            <Button variant="outlined" color="error" onClick={onRequestDelete} disabled={deleting}>
              {t("common.delete")}
            </Button>
          </Stack>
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
            instantBookEnabled={instantBookEnabled}
            instantBookMinRating={instantBookMinRating}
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
