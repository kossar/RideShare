import AlertIcon from "@mui/icons-material/NotificationsActiveOutlined";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  CircularProgress,
  Collapse,
  Divider,
  FormControl,
  Grid,
  InputLabel,
  MenuItem,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { FormEvent, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import type { GeocodeSuggestionModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ESTONIAN_CITIES, findCityNameByCoords } from "../../helpers/estonianCities";
import { AlertService } from "../../services/AlertService";
import LocationAutocomplete from "../LocationAutocomplete";

export type AdSortOption = "newest" | "startAtAsc" | "priceAsc" | "priceDesc";

export interface AdFilterState {
  originCity: string;
  destinationCity: string;
  fromDate: string;
  toDate: string;
  maxPrice: string;
  minSeats: string;
  originLat?: string;
  originLng?: string;
  destLat?: string;
  destLng?: string;
  maxDetourKm?: string;
  luggageSize?: string;
  petsAllowed?: string;
  smokingAllowed?: string;
  flexiblePickup?: string;
  sortBy: AdSortOption;
  page: number;
}

const VALID_SORTS: readonly AdSortOption[] = ["newest", "startAtAsc", "priceAsc", "priceDesc"];
const VALID_LUGGAGE_SIZES = ["None", "Small", "Medium", "Large"] as const;
const QUICK_CITY_PRESETS = ESTONIAN_CITIES.slice(0, 8);

export const EMPTY_AD_FILTERS: AdFilterState = {
  originCity: "",
  destinationCity: "",
  fromDate: "",
  toDate: "",
  maxPrice: "",
  minSeats: "",
  originLat: "",
  originLng: "",
  destLat: "",
  destLng: "",
  maxDetourKm: "",
  luggageSize: "",
  petsAllowed: "",
  smokingAllowed: "",
  flexiblePickup: "",
  sortBy: "newest",
  page: 1,
};

export function hasCorridorFilters(filters: AdFilterState): boolean {
  return Boolean(
    filters.originLat?.trim() &&
    filters.originLng?.trim() &&
    filters.destLat?.trim() &&
    filters.destLng?.trim()
  );
}

export function hasActiveAdFilters(filters: AdFilterState): boolean {
  return Boolean(
    filters.originCity ||
    filters.destinationCity ||
    filters.fromDate ||
    filters.toDate ||
    filters.maxPrice ||
    filters.minSeats ||
    filters.luggageSize ||
    filters.petsAllowed ||
    filters.smokingAllowed ||
    filters.flexiblePickup ||
    hasCorridorFilters(filters)
  );
}

function parseBoolParam(raw: string | null): string {
  if (!raw) return "";
  const normalized = raw.trim().toLowerCase();
  return normalized === "true" || normalized === "false" ? normalized : "";
}

function parseLuggageParam(raw: string | null): string {
  if (!raw) return "";
  const normalized = raw.trim().toLowerCase();
  const matched = VALID_LUGGAGE_SIZES.find((v) => v.toLowerCase() === normalized);
  return matched ?? "";
}

export function parseAdFiltersFromSearchParams(params: URLSearchParams): AdFilterState {
  const rawSort = params.get("sortBy") ?? "newest";
  const sortBy: AdSortOption = VALID_SORTS.includes(rawSort as AdSortOption)
    ? (rawSort as AdSortOption)
    : "newest";
  const parsedPage = Number.parseInt(params.get("page") ?? "1", 10);
  const page = Number.isFinite(parsedPage) && parsedPage >= 1 ? parsedPage : 1;

  return {
    originCity: params.get("originCity") ?? "",
    destinationCity: params.get("destinationCity") ?? "",
    fromDate: params.get("fromDate") ?? "",
    toDate: params.get("toDate") ?? "",
    maxPrice: params.get("maxPrice") ?? "",
    minSeats: params.get("minSeats") ?? "",
    originLat: params.get("originLat") ?? "",
    originLng: params.get("originLng") ?? "",
    destLat: params.get("destLat") ?? "",
    destLng: params.get("destLng") ?? "",
    maxDetourKm: params.get("maxDetourKm") ?? "",
    luggageSize: parseLuggageParam(params.get("luggageSize")),
    petsAllowed: parseBoolParam(params.get("petsAllowed")),
    smokingAllowed: parseBoolParam(params.get("smokingAllowed")),
    flexiblePickup: parseBoolParam(params.get("flexiblePickup")),
    sortBy,
    page,
  };
}

function appendCommonFilterParams(params: URLSearchParams, filters: AdFilterState): void {
  if (filters.originCity.trim()) params.set("originCity", filters.originCity.trim());
  if (filters.destinationCity.trim()) params.set("destinationCity", filters.destinationCity.trim());
  if (filters.fromDate.trim()) params.set("fromDate", filters.fromDate.trim());
  if (filters.toDate.trim()) params.set("toDate", filters.toDate.trim());
  if (filters.maxPrice.trim()) params.set("maxPrice", filters.maxPrice.trim());
  if (filters.minSeats.trim()) params.set("minSeats", filters.minSeats.trim());
  if (filters.luggageSize?.trim()) params.set("luggageSize", filters.luggageSize.trim());
  if (filters.petsAllowed?.trim()) params.set("petsAllowed", filters.petsAllowed.trim());
  if (filters.smokingAllowed?.trim()) params.set("smokingAllowed", filters.smokingAllowed.trim());
  if (filters.flexiblePickup?.trim()) params.set("flexiblePickup", filters.flexiblePickup.trim());
  if (hasCorridorFilters(filters)) {
    params.set("originLat", filters.originLat!.trim());
    params.set("originLng", filters.originLng!.trim());
    params.set("destLat", filters.destLat!.trim());
    params.set("destLng", filters.destLng!.trim());
    if (filters.maxDetourKm?.trim()) params.set("maxDetourKm", filters.maxDetourKm.trim());
  }
  if (filters.sortBy && filters.sortBy !== "newest") params.set("sortBy", filters.sortBy);
}

export function toAdSearchParams(filters: AdFilterState): URLSearchParams {
  const params = new URLSearchParams();
  appendCommonFilterParams(params, filters);
  if (filters.page > 1) params.set("page", String(filters.page));
  return params;
}

export function buildAdListEndpoint(
  baseEndpoint: string,
  filters: AdFilterState,
  pageSize: number
): string {
  const params = new URLSearchParams();
  params.set("page", String(filters.page));
  params.set("pageSize", String(pageSize));
  appendCommonFilterParams(params, filters);
  return `${baseEndpoint}?${params.toString()}`;
}

export interface AdFilterBarProps {
  adType?: "Need" | "Offer";
  filters: AdFilterState;
  totalCount: number;
  loading: boolean;
  hasError?: boolean;
  onApply: (next: AdFilterState) => void;
  onReset: () => void;
  onSortChange: (sortBy: AdSortOption) => void;
}

const AdFilterBar = ({
  adType,
  filters,
  totalCount,
  loading,
  hasError = false,
  onApply,
  onReset,
  onSortChange,
}: AdFilterBarProps) => {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { auth } = useContext(AppContext);
  const [open, setOpen] = useState(() => hasActiveAdFilters(filters));
  const [draft, setDraft] = useState<AdFilterState>(filters);
  const labelByCoordsRef = useRef<Map<string, { label: string; city: string }>>(new Map());
  const resolveCoordLabel = (latStr?: string, lngStr?: string): string => {
    const lat = latStr?.trim() ?? "";
    const lng = lngStr?.trim() ?? "";
    if (!lat || !lng) return "";
    return (
      labelByCoordsRef.current.get(`${lat},${lng}`)?.label ||
      findCityNameByCoords(lat, lng) ||
      `${lat}, ${lng}`
    );
  };
  const [corridorOriginLabel, setCorridorOriginLabel] = useState(() =>
    resolveCoordLabel(filters.originLat, filters.originLng)
  );
  const [corridorDestLabel, setCorridorDestLabel] = useState(() =>
    resolveCoordLabel(filters.destLat, filters.destLng)
  );
  const [savingAlert, setSavingAlert] = useState(false);
  const [alertFeedback, setAlertFeedback] = useState<{
    severity: "success" | "warning" | "error";
    message: string;
  } | null>(null);

  useEffect(() => {
    setDraft(filters);
    setCorridorOriginLabel(resolveCoordLabel(filters.originLat, filters.originLng));
    setCorridorDestLabel(resolveCoordLabel(filters.destLat, filters.destLng));
  }, [filters]);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    onApply({ ...draft, page: 1 });
  };

  const handleReset = () => {
    setDraft({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy });
    setCorridorOriginLabel("");
    setCorridorDestLabel("");
    setAlertFeedback(null);
    onReset();
  };

  const resolveCityForAlert = (cityText: string, latStr?: string, lngStr?: string): string => {
    if (cityText.trim()) return cityText.trim();
    const lat = latStr?.trim() ?? "";
    const lng = lngStr?.trim() ?? "";
    if (!lat || !lng) return "";
    return (
      labelByCoordsRef.current.get(`${lat},${lng}`)?.city || findCityNameByCoords(lat, lng) || ""
    );
  };

  const handleSaveAlert = async () => {
    if (!auth.token) {
      navigate("/login");
      return;
    }

    const originCity = resolveCityForAlert(draft.originCity, draft.originLat, draft.originLng);
    const destinationCity = resolveCityForAlert(
      draft.destinationCity,
      draft.destLat,
      draft.destLng
    );

    if (!originCity && !destinationCity) {
      setAlertFeedback({ severity: "warning", message: t("ads.filter.alertRequiresCity") });
      return;
    }

    const rawPrice = draft.maxPrice.trim();
    const parsedPrice = rawPrice ? Number(rawPrice) : null;
    const rawSeats = draft.minSeats.trim();
    const parsedSeats = rawSeats ? Number.parseInt(rawSeats, 10) : null;

    setSavingAlert(true);
    setAlertFeedback(null);
    const res = await AlertService.create(
      {
        adType: adType ?? "Offer",
        originCity: originCity || null,
        destinationCity: destinationCity || null,
        fromDate: draft.fromDate.trim() || null,
        toDate: draft.toDate.trim() || null,
        maxPrice: parsedPrice !== null && Number.isFinite(parsedPrice) ? parsedPrice : null,
        minSeats: parsedSeats !== null && Number.isFinite(parsedSeats) ? parsedSeats : null,
      },
      auth.token
    );
    setSavingAlert(false);

    if (res.ok) {
      setAlertFeedback({ severity: "success", message: t("ads.filter.alertSaved") });
    } else {
      setAlertFeedback({
        severity: "error",
        message: res.messages?.filter(Boolean).join(" ") || t("ads.filter.alertSaveFailed"),
      });
    }
  };

  const selectedCorridorOrigin = findCityNameByCoords(draft.originLat ?? "", draft.originLng ?? "");
  const selectedCorridorDest = findCityNameByCoords(draft.destLat ?? "", draft.destLng ?? "");

  const applyCorridorPreset = (side: "origin" | "dest", cityName: string) => {
    const found = ESTONIAN_CITIES.find((c) => c.name === cityName);
    const currentlySelected =
      side === "origin" ? selectedCorridorOrigin === cityName : selectedCorridorDest === cityName;

    if (side === "origin") {
      if (currentlySelected || !found) {
        setDraft((prev) => ({ ...prev, originLat: "", originLng: "" }));
        setCorridorOriginLabel("");
      } else {
        const lat = String(found.lat);
        const lng = String(found.lng);
        labelByCoordsRef.current.set(`${lat},${lng}`, { label: found.name, city: found.name });
        setDraft((prev) => ({ ...prev, originLat: lat, originLng: lng }));
        setCorridorOriginLabel(found.name);
      }
      return;
    }

    if (currentlySelected || !found) {
      setDraft((prev) => ({ ...prev, destLat: "", destLng: "" }));
      setCorridorDestLabel("");
    } else {
      const lat = String(found.lat);
      const lng = String(found.lng);
      labelByCoordsRef.current.set(`${lat},${lng}`, { label: found.name, city: found.name });
      setDraft((prev) => ({ ...prev, destLat: lat, destLng: lng }));
      setCorridorDestLabel(found.name);
    }
  };

  const handleCorridorSuggestion = (
    side: "origin" | "dest",
    suggestion: GeocodeSuggestionModel
  ) => {
    if (suggestion.latitude == null || suggestion.longitude == null) {
      return;
    }
    const lat = String(suggestion.latitude);
    const lng = String(suggestion.longitude);
    const label =
      suggestion.displayName || suggestion.city || suggestion.address || `${lat}, ${lng}`;
    const city = suggestion.city || suggestion.displayName || "";
    labelByCoordsRef.current.set(`${lat},${lng}`, { label, city });

    if (side === "origin") {
      setDraft((prev) => ({ ...prev, originLat: lat, originLng: lng }));
      setCorridorOriginLabel(label);
    } else {
      setDraft((prev) => ({ ...prev, destLat: lat, destLng: lng }));
      setCorridorDestLabel(label);
    }
  };

  const clearCorridorSide = (side: "origin" | "dest") => {
    if (side === "origin") {
      setDraft((prev) => ({ ...prev, originLat: "", originLng: "" }));
      setCorridorOriginLabel("");
    } else {
      setDraft((prev) => ({ ...prev, destLat: "", destLng: "" }));
      setCorridorDestLabel("");
    }
  };

  const resultUnit = t("common.result", { count: totalCount });

  return (
    <Box sx={{ mt: 2, mb: 2 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "stretch", sm: "center" }}
        spacing={1.5}
        sx={{ mb: 1.5 }}
      >
        <Stack direction="row" spacing={1.5} alignItems="center">
          <Button
            variant="outlined"
            size="small"
            onClick={() => setOpen((prev) => !prev)}
            aria-expanded={open}
          >
            {open ? t("ads.filter.hideFilters") : t("ads.filter.searchAndFilters")}
          </Button>
          {!loading && !hasError ? (
            <Typography variant="body2" color="text.secondary">
              {t("ads.filter.foundCount", { count: totalCount, unit: resultUnit })}
            </Typography>
          ) : null}
        </Stack>

        <FormControl size="small" sx={{ minWidth: 200 }}>
          <InputLabel id="ad-sort-select-label">{t("ads.filter.sortLabel")}</InputLabel>
          <Select
            labelId="ad-sort-select-label"
            id="ad-sort-select"
            label={t("ads.filter.sortLabel")}
            value={filters.sortBy}
            onChange={(e) => onSortChange(e.target.value as AdSortOption)}
          >
            <MenuItem value="newest">{t("ads.filter.sortNewest")}</MenuItem>
            <MenuItem value="startAtAsc">{t("ads.filter.sortStartAtAsc")}</MenuItem>
            <MenuItem value="priceAsc">{t("ads.filter.sortPriceAsc")}</MenuItem>
            <MenuItem value="priceDesc">{t("ads.filter.sortPriceDesc")}</MenuItem>
          </Select>
        </FormControl>
      </Stack>

      <Collapse in={open} unmountOnExit>
        <Card variant="outlined" sx={{ mb: 2 }}>
          <CardContent>
            <Box component="form" onSubmit={handleSubmit}>
              <Grid container spacing={2}>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.originCity")}
                    size="small"
                    fullWidth
                    value={draft.originCity}
                    onChange={(e) => setDraft((prev) => ({ ...prev, originCity: e.target.value }))}
                  />
                </Grid>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.destinationCity")}
                    size="small"
                    fullWidth
                    value={draft.destinationCity}
                    onChange={(e) =>
                      setDraft((prev) => ({ ...prev, destinationCity: e.target.value }))
                    }
                  />
                </Grid>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.fromDate")}
                    type="date"
                    size="small"
                    fullWidth
                    InputLabelProps={{ shrink: true }}
                    value={draft.fromDate}
                    onChange={(e) => setDraft((prev) => ({ ...prev, fromDate: e.target.value }))}
                  />
                </Grid>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.toDate")}
                    type="date"
                    size="small"
                    fullWidth
                    InputLabelProps={{ shrink: true }}
                    value={draft.toDate}
                    onChange={(e) => setDraft((prev) => ({ ...prev, toDate: e.target.value }))}
                  />
                </Grid>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.maxPrice")}
                    type="number"
                    size="small"
                    fullWidth
                    inputProps={{ min: 0, step: "0.01" }}
                    value={draft.maxPrice}
                    onChange={(e) => setDraft((prev) => ({ ...prev, maxPrice: e.target.value }))}
                  />
                </Grid>
                <Grid item xs={12} sm={6}>
                  <TextField
                    label={t("ads.filter.minSeats")}
                    type="number"
                    size="small"
                    fullWidth
                    inputProps={{ min: 1, max: 50 }}
                    value={draft.minSeats}
                    onChange={(e) => setDraft((prev) => ({ ...prev, minSeats: e.target.value }))}
                  />
                </Grid>
              </Grid>

              <Divider sx={{ my: 2 }} />

              <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 1.5 }}>
                {t("ads.filter.preferencesTitle")}
              </Typography>
              <Grid container spacing={2}>
                <Grid item xs={12} sm={6} md={3}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="filter-luggage-label">
                      {t("ads.preferences.luggageLabel")}
                    </InputLabel>
                    <Select
                      labelId="filter-luggage-label"
                      id="filter-luggage-select"
                      label={t("ads.preferences.luggageLabel")}
                      value={draft.luggageSize ?? ""}
                      onChange={(e) =>
                        setDraft((prev) => ({ ...prev, luggageSize: e.target.value }))
                      }
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.anyOption")}</em>
                      </MenuItem>
                      <MenuItem value="None">{t("ads.preferences.luggageNone")}</MenuItem>
                      <MenuItem value="Small">{t("ads.preferences.luggageSmall")}</MenuItem>
                      <MenuItem value="Medium">{t("ads.preferences.luggageMedium")}</MenuItem>
                      <MenuItem value="Large">{t("ads.preferences.luggageLarge")}</MenuItem>
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={6} md={3}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="filter-pets-label">{t("ads.preferences.petsLabel")}</InputLabel>
                    <Select
                      labelId="filter-pets-label"
                      id="filter-pets-select"
                      label={t("ads.preferences.petsLabel")}
                      value={draft.petsAllowed ?? ""}
                      onChange={(e) =>
                        setDraft((prev) => ({ ...prev, petsAllowed: e.target.value }))
                      }
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.anyOption")}</em>
                      </MenuItem>
                      <MenuItem value="true">{t("ads.preferences.petsAllowed")}</MenuItem>
                      <MenuItem value="false">{t("ads.preferences.petsNotAllowed")}</MenuItem>
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={6} md={3}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="filter-smoking-label">
                      {t("ads.preferences.smokingLabel")}
                    </InputLabel>
                    <Select
                      labelId="filter-smoking-label"
                      id="filter-smoking-select"
                      label={t("ads.preferences.smokingLabel")}
                      value={draft.smokingAllowed ?? ""}
                      onChange={(e) =>
                        setDraft((prev) => ({ ...prev, smokingAllowed: e.target.value }))
                      }
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.anyOption")}</em>
                      </MenuItem>
                      <MenuItem value="false">{t("ads.preferences.smokingNotAllowed")}</MenuItem>
                      <MenuItem value="true">{t("ads.preferences.smokingAllowed")}</MenuItem>
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={6} md={3}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="filter-pickup-label">
                      {t("ads.preferences.pickupLabel")}
                    </InputLabel>
                    <Select
                      labelId="filter-pickup-label"
                      id="filter-pickup-select"
                      label={t("ads.preferences.pickupLabel")}
                      value={draft.flexiblePickup ?? ""}
                      onChange={(e) =>
                        setDraft((prev) => ({ ...prev, flexiblePickup: e.target.value }))
                      }
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.anyOption")}</em>
                      </MenuItem>
                      <MenuItem value="true">{t("ads.preferences.flexiblePickup")}</MenuItem>
                      <MenuItem value="false">{t("ads.preferences.fixedPickup")}</MenuItem>
                    </Select>
                  </FormControl>
                </Grid>
              </Grid>

              <Divider sx={{ my: 2 }} />

              <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 1.5 }}>
                {t("ads.filter.corridorTitle")}
              </Typography>
              <Grid container spacing={2}>
                <Grid item xs={12} sm={5}>
                  <LocationAutocomplete
                    id="corridor-origin-autocomplete"
                    label={t("ads.filter.corridorOrigin")}
                    placeholder={t("ads.filter.corridorAutocompletePlaceholder")}
                    noOptionsText={
                      auth.token
                        ? t("wizard.locationAutocompleteNoOptions")
                        : t("ads.filter.corridorGeocodeSignInHint")
                    }
                    value={corridorOriginLabel}
                    onSelectSuggestion={(s) => handleCorridorSuggestion("origin", s)}
                    onClear={() => clearCorridorSide("origin")}
                    sx={{ mb: 0.75 }}
                  />
                  <Stack
                    direction="row"
                    flexWrap="wrap"
                    gap={0.5}
                    alignItems="center"
                    role="group"
                    aria-label={`${t("ads.filter.corridorOrigin")} — ${t("ads.filter.corridorQuickCities")}`}
                  >
                    <Typography variant="caption" color="text.secondary" sx={{ mr: 0.5 }}>
                      {t("ads.filter.corridorQuickCities")}:
                    </Typography>
                    {QUICK_CITY_PRESETS.map((city) => {
                      const active = selectedCorridorOrigin === city.name;
                      return (
                        <Chip
                          key={`origin-${city.name}`}
                          label={city.name}
                          size="small"
                          clickable
                          color={active ? "primary" : "default"}
                          variant={active ? "filled" : "outlined"}
                          aria-pressed={active}
                          onClick={() => applyCorridorPreset("origin", city.name)}
                        />
                      );
                    })}
                  </Stack>
                </Grid>
                <Grid item xs={12} sm={5}>
                  <LocationAutocomplete
                    id="corridor-dest-autocomplete"
                    label={t("ads.filter.corridorDestination")}
                    placeholder={t("ads.filter.corridorAutocompletePlaceholder")}
                    noOptionsText={
                      auth.token
                        ? t("wizard.locationAutocompleteNoOptions")
                        : t("ads.filter.corridorGeocodeSignInHint")
                    }
                    value={corridorDestLabel}
                    onSelectSuggestion={(s) => handleCorridorSuggestion("dest", s)}
                    onClear={() => clearCorridorSide("dest")}
                    sx={{ mb: 0.75 }}
                  />
                  <Stack
                    direction="row"
                    flexWrap="wrap"
                    gap={0.5}
                    alignItems="center"
                    role="group"
                    aria-label={`${t("ads.filter.corridorDestination")} — ${t("ads.filter.corridorQuickCities")}`}
                  >
                    <Typography variant="caption" color="text.secondary" sx={{ mr: 0.5 }}>
                      {t("ads.filter.corridorQuickCities")}:
                    </Typography>
                    {QUICK_CITY_PRESETS.map((city) => {
                      const active = selectedCorridorDest === city.name;
                      return (
                        <Chip
                          key={`dest-${city.name}`}
                          label={city.name}
                          size="small"
                          clickable
                          color={active ? "primary" : "default"}
                          variant={active ? "filled" : "outlined"}
                          aria-pressed={active}
                          onClick={() => applyCorridorPreset("dest", city.name)}
                        />
                      );
                    })}
                  </Stack>
                </Grid>
                <Grid item xs={12} sm={2}>
                  <TextField
                    label={t("ads.filter.corridorMaxDetour")}
                    type="number"
                    size="small"
                    fullWidth
                    placeholder="25"
                    inputProps={{ min: 1, max: 100 }}
                    value={draft.maxDetourKm ?? ""}
                    onChange={(e) => setDraft((prev) => ({ ...prev, maxDetourKm: e.target.value }))}
                  />
                </Grid>
              </Grid>

              <Stack
                direction={{ xs: "column", sm: "row" }}
                spacing={1.5}
                justifyContent="space-between"
                alignItems={{ xs: "stretch", sm: "center" }}
                sx={{ mt: 2 }}
              >
                <Box>
                  {adType ? (
                    <Button
                      type="button"
                      variant="outlined"
                      color="secondary"
                      startIcon={
                        savingAlert ? <CircularProgress size={16} color="inherit" /> : <AlertIcon />
                      }
                      disabled={savingAlert}
                      onClick={() => void handleSaveAlert()}
                    >
                      {t("ads.filter.saveAlert")}
                    </Button>
                  ) : null}
                </Box>
                <Stack direction="row" spacing={1.5} justifyContent="flex-end">
                  <Button type="button" variant="outlined" onClick={handleReset}>
                    {t("common.reset")}
                  </Button>
                  <Button type="submit" variant="contained">
                    {t("common.search")}
                  </Button>
                </Stack>
              </Stack>
            </Box>
            {alertFeedback ? (
              <Alert
                severity={alertFeedback.severity}
                onClose={() => setAlertFeedback(null)}
                action={
                  alertFeedback.severity === "success" ? (
                    <Button
                      color="inherit"
                      size="small"
                      component={RouterLink}
                      to="/account/profile?tab=alerts"
                    >
                      {t("ads.filter.alertManageLink")}
                    </Button>
                  ) : undefined
                }
                sx={{ mt: 2 }}
              >
                {alertFeedback.message}
              </Alert>
            ) : null}
          </CardContent>
        </Card>
      </Collapse>
    </Box>
  );
};

export default AdFilterBar;
