import ArrowForwardRoundedIcon from "@mui/icons-material/ArrowForwardRounded";
import DirectionsCarRoundedIcon from "@mui/icons-material/DirectionsCarRounded";
import PersonSearchRoundedIcon from "@mui/icons-material/PersonSearchRounded";
import ScheduleRoundedIcon from "@mui/icons-material/ScheduleRounded";
import { Box, Button, Card, CardContent, Chip, Divider, Stack, Typography } from "@mui/material";
import { useContext } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { TransportAdListModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import RatingBadge from "../reviews/RatingBadge";
import VerifiedEmailBadge from "../reviews/VerifiedEmailBadge";
import RidePreferenceChips, { hasRidePreferences } from "../ads/RidePreferenceChips";
import CardLogin from "./CardLogin";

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
  const appState = useContext(AppContext);
  const isNeed = Boolean(props.transportAd.isTransportNeed);
  const seatCount = props.transportAd.personSeatCount ?? 0;
  const remainingSeatCount = props.transportAd.remainingSeatCount;
  const hasRemaining = !isNeed && typeof remainingSeatCount === "number";
  const isFull = hasRemaining && remainingSeatCount <= 0;
  const accentColor = isNeed ? "primary.main" : "info.main";
  const accentContrast = isNeed ? "primary.contrastText" : "info.contrastText";

  const unit = t("common.seat", { count: seatCount });
  const adTitle = isNeed
    ? t("ads.card.needTitle", { count: seatCount, unit })
    : hasRemaining
      ? t("ads.card.offerRemainingTitle", { remaining: remainingSeatCount, total: seatCount })
      : t("ads.card.offerTitle", { count: seatCount, unit });

  const createdAtText = t("ads.card.createdAt", {
    date: props.transportAd.createdAt
      ? ToTextHelper.dateToText(props.transportAd.createdAt, lang)
      : "-",
  });

  return (
    <Card
      onClick={props.onSelect}
      onMouseEnter={props.onHoverStart}
      onMouseLeave={props.onHoverEnd}
      data-selected={props.selected ? "true" : undefined}
      sx={{
        my: 2,
        borderLeft: 5,
        borderLeftColor: accentColor,
        borderColor: props.selected || props.hovered ? accentColor : undefined,
        boxShadow: props.selected ? 4 : props.hovered ? 2 : undefined,
        cursor: props.onSelect ? "pointer" : undefined,
        "&:hover": {
          borderColor: accentColor,
        },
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

            {hasRidePreferences(props.transportAd) ? (
              <Box sx={{ mt: 1 }}>
                <RidePreferenceChips preferences={props.transportAd} size="small" />
              </Box>
            ) : null}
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
                {t("ads.card.price")}
              </Typography>
              <Typography variant="h5" component="p" fontWeight={800} color={accentColor}>
                {props.transportAd.price ?? 0} €
              </Typography>
            </Box>

            {appState.auth.token === null ? (
              <CardLogin name={t("ads.card.loginToView")} />
            ) : (
              <Button
                title={t("common.view")}
                variant="contained"
                color={isNeed ? "primary" : "info"}
                size="medium"
                component={RouterLink}
                to={
                  isNeed
                    ? `/transportneeds/${props.transportAd.id}`
                    : `/transportoffers/${props.transportAd.id}`
                }
                sx={{ px: 3 }}
              >
                {t("common.view")}
              </Button>
            )}
          </Stack>
        </Stack>
      </CardContent>
    </Card>
  );
};

export default CardContainer;
