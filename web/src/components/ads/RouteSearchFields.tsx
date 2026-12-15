import SwapHorizRoundedIcon from "@mui/icons-material/SwapHorizRounded";
import { Box, Chip, Grid, IconButton, Stack, Tooltip, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../../api/types";
import { findCityNameByCoords } from "../../helpers/estonianCities";
import { QUICK_CITY_PRESETS } from "../../helpers/routeSearchHelpers";
import LocationAutocomplete from "../LocationAutocomplete";

export interface RouteSearchFieldsProps {
  idPrefix: string;
  originCity: string;
  destinationCity: string;
  originLat?: string;
  originLng?: string;
  destLat?: string;
  destLng?: string;
  originDisplayLabel?: string;
  destDisplayLabel?: string;
  originMdCols?: number;
  destMdCols?: number;
  destinationError?: boolean;
  onOriginTextChange: (text: string) => void;
  onDestinationTextChange: (text: string) => void;
  onSelectOriginSuggestion: (suggestion: GeocodeSuggestionModel) => void;
  onSelectDestinationSuggestion: (suggestion: GeocodeSuggestionModel) => void;
  onClearOrigin: () => void;
  onClearDestination: () => void;
  onToggleOriginPreset: (cityName: string) => void;
  onToggleDestinationPreset: (cityName: string) => void;
  onSwap: () => void;
}

const RouteSearchFields = ({
  idPrefix,
  originCity,
  destinationCity,
  originLat = "",
  originLng = "",
  destLat = "",
  destLng = "",
  originDisplayLabel,
  destDisplayLabel,
  originMdCols = 3.5,
  destMdCols = 3.5,
  destinationError = false,
  onOriginTextChange,
  onDestinationTextChange,
  onSelectOriginSuggestion,
  onSelectDestinationSuggestion,
  onClearOrigin,
  onClearDestination,
  onToggleOriginPreset,
  onToggleDestinationPreset,
  onSwap,
}: RouteSearchFieldsProps) => {
  const { t } = useTranslation();

  const selectedOriginPreset = findCityNameByCoords(originLat, originLng);
  const selectedDestPreset = findCityNameByCoords(destLat, destLng);
  const originValue = originDisplayLabel || originCity;
  const destValue = destDisplayLabel || destinationCity;
  const swapLabel = t("ads.filter.swapRoute");

  return (
    <>
      <Grid item xs={12} md={originMdCols}>
        <LocationAutocomplete
          id={`${idPrefix}-origin`}
          freeSolo
          label={t("ads.filter.originCity")}
          placeholder={t("ads.filter.corridorAutocompletePlaceholder")}
          value={originValue}
          onInputTextChange={onOriginTextChange}
          onSelectSuggestion={onSelectOriginSuggestion}
          onClear={onClearOrigin}
          sx={{ mb: 0.75 }}
        />
        <Stack
          direction="row"
          flexWrap="wrap"
          gap={0.5}
          alignItems="center"
          role="group"
          aria-label={`${t("ads.filter.originCity")} — ${t("ads.filter.corridorQuickCities")}`}
        >
          <Typography variant="caption" color="text.secondary" sx={{ mr: 0.5 }}>
            {t("ads.filter.corridorQuickCities")}:
          </Typography>
          {QUICK_CITY_PRESETS.map((city) => {
            const active = selectedOriginPreset === city.name;
            return (
              <Chip
                key={`origin-${city.name}`}
                label={city.name}
                size="small"
                clickable
                color={active ? "primary" : "default"}
                variant={active ? "filled" : "outlined"}
                aria-pressed={active}
                onClick={() => onToggleOriginPreset(city.name)}
              />
            );
          })}
        </Stack>
      </Grid>

      <Grid
        item
        xs={12}
        md="auto"
        sx={{
          display: "flex",
          justifyContent: "center",
          alignItems: "flex-start",
        }}
      >
        <Box sx={{ height: { md: 40 }, display: "flex", alignItems: "center" }}>
          <Tooltip title={swapLabel}>
            <IconButton
              type="button"
              size="small"
              onClick={onSwap}
              aria-label={swapLabel}
              sx={{
                border: 1,
                borderColor: "divider",
                transform: { xs: "rotate(90deg)", md: "none" },
              }}
            >
              <SwapHorizRoundedIcon fontSize="small" />
            </IconButton>
          </Tooltip>
        </Box>
      </Grid>

      <Grid item xs={12} md={destMdCols}>
        <LocationAutocomplete
          id={`${idPrefix}-destination`}
          freeSolo
          label={t("ads.filter.destinationCity")}
          placeholder={t("ads.filter.corridorAutocompletePlaceholder")}
          value={destValue}
          error={destinationError}
          onInputTextChange={onDestinationTextChange}
          onSelectSuggestion={onSelectDestinationSuggestion}
          onClear={onClearDestination}
          sx={{ mb: 0.75 }}
        />
        <Stack
          direction="row"
          flexWrap="wrap"
          gap={0.5}
          alignItems="center"
          role="group"
          aria-label={`${t("ads.filter.destinationCity")} — ${t("ads.filter.corridorQuickCities")}`}
        >
          <Typography variant="caption" color="text.secondary" sx={{ mr: 0.5 }}>
            {t("ads.filter.corridorQuickCities")}:
          </Typography>
          {QUICK_CITY_PRESETS.map((city) => {
            const active = selectedDestPreset === city.name;
            return (
              <Chip
                key={`dest-${city.name}`}
                label={city.name}
                size="small"
                clickable
                color={active ? "primary" : "default"}
                variant={active ? "filled" : "outlined"}
                aria-pressed={active}
                onClick={() => onToggleDestinationPreset(city.name)}
              />
            );
          })}
        </Stack>
      </Grid>
    </>
  );
};

export default RouteSearchFields;
