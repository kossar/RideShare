import AlertIcon from "@mui/icons-material/NotificationsActiveOutlined";
import BoltRoundedIcon from "@mui/icons-material/BoltRounded";
import SearchIcon from "@mui/icons-material/Search";
import TuneIcon from "@mui/icons-material/Tune";
import VerifiedIcon from "@mui/icons-material/VerifiedOutlined";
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
import { FormEvent, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useLocation, useNavigate } from "react-router-dom";
import type { DepartureTimeWindow, GeocodeSuggestionModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import {
  buildCreateAlertPayloadFromFilters,
  resolveCityFromFiltersOrCoords,
} from "../../helpers/alertHelpers";
import {
  DEPARTURE_WINDOW_LABELS,
  getLocalUtcOffsetMinutes,
  parseDepartureWindowsParam,
  parseUtcOffsetMinutesParam,
  toggleDepartureWindow,
} from "../../helpers/departureWindowHelpers";
import {
  applyRouteSuggestion,
  applyRouteTextChange,
  hasIdenticalRouteEndpoints,
  resolveRouteCoordLabel,
  RouteCoordLabelEntry,
  swapRouteEndpoints,
  toggleRouteCityPreset,
} from "../../helpers/routeSearchHelpers";
import { AlertService } from "../../services/AlertService";
import DepartureTimeWindowChips from "./DepartureTimeWindowChips";
import { formatPaymentMethodLabel } from "./PaymentMethodChips";
import RouteSearchFields from "./RouteSearchFields";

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
  paymentMethod?: string;
  petsAllowed?: string;
  smokingAllowed?: string;
  flexiblePickup?: string;
  instantBookOnly?: string;
  includeFull?: string;
  minRating?: string;
  verifiedEmailOnly?: string;
  departureWindows: DepartureTimeWindow[];
  utcOffsetMinutes?: string;
  sortBy: AdSortOption;
  page: number;
}

const VALID_SORTS: readonly AdSortOption[] = ["newest", "startAtAsc", "priceAsc", "priceDesc"];
const VALID_LUGGAGE_SIZES = ["None", "Small", "Medium", "Large"] as const;
const VALID_PAYMENT_METHODS = ["Cash", "BankTransfer"] as const;
const MIN_RATING_OPTIONS = ["3", "3.5", "4", "4.5"] as const;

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
  paymentMethod: "",
  petsAllowed: "",
  smokingAllowed: "",
  flexiblePickup: "",
  instantBookOnly: "",
  includeFull: "",
  minRating: "",
  verifiedEmailOnly: "",
  departureWindows: [],
  utcOffsetMinutes: "",
  sortBy: "newest",
  page: 1,
};

export function hasOriginCorridor(filters: AdFilterState): boolean {
  return Boolean(filters.originLat?.trim() && filters.originLng?.trim());
}

export function hasDestCorridor(filters: AdFilterState): boolean {
  return Boolean(filters.destLat?.trim() && filters.destLng?.trim());
}

export function hasCorridorFilters(filters: AdFilterState): boolean {
  return hasOriginCorridor(filters) || hasDestCorridor(filters);
}

export function countActiveSecondaryFilters(filters: AdFilterState): number {
  let count = 0;
  if (filters.toDate.trim()) count += 1;
  if (filters.maxPrice.trim()) count += 1;
  if (filters.minSeats.trim()) count += 1;
  if (filters.minRating?.trim()) count += 1;
  if (filters.luggageSize?.trim()) count += 1;
  if (filters.paymentMethod?.trim()) count += 1;
  if (filters.petsAllowed?.trim()) count += 1;
  if (filters.smokingAllowed?.trim()) count += 1;
  if (filters.flexiblePickup?.trim()) count += 1;
  if (hasCorridorFilters(filters) && filters.maxDetourKm?.trim()) count += 1;
  return count;
}

export function hasSecondaryAdFilters(filters: AdFilterState): boolean {
  return countActiveSecondaryFilters(filters) > 0;
}

export function hasActiveAdFilters(filters: AdFilterState): boolean {
  return Boolean(
    filters.originCity ||
    filters.destinationCity ||
    filters.fromDate ||
    filters.instantBookOnly === "true" ||
    filters.includeFull === "true" ||
    filters.verifiedEmailOnly === "true" ||
    filters.departureWindows.length > 0 ||
    hasSecondaryAdFilters(filters)
  );
}

function parseBoolParam(raw: string | null): string {
  if (!raw) return "";
  const normalized = raw.trim().toLowerCase();
  return normalized === "true" || normalized === "false" ? normalized : "";
}

function parseMinRatingParam(raw: string | null): string {
  if (!raw) return "";
  const trimmed = raw.trim();
  const parsed = Number(trimmed);
  if (!Number.isFinite(parsed) || parsed < 1 || parsed > 5) {
    return "";
  }
  return trimmed;
}

function parseLuggageParam(raw: string | null): string {
  if (!raw) return "";
  const normalized = raw.trim().toLowerCase();
  const matched = VALID_LUGGAGE_SIZES.find((v) => v.toLowerCase() === normalized);
  return matched ?? "";
}

function parsePaymentMethodParam(raw: string | null): string {
  if (!raw) return "";
  const normalized = raw.trim().toLowerCase();
  const matched = VALID_PAYMENT_METHODS.find((v) => v.toLowerCase() === normalized);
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
    paymentMethod: parsePaymentMethodParam(params.get("paymentMethod")),
    petsAllowed: parseBoolParam(params.get("petsAllowed")),
    smokingAllowed: parseBoolParam(params.get("smokingAllowed")),
    flexiblePickup: parseBoolParam(params.get("flexiblePickup")),
    instantBookOnly: parseBoolParam(params.get("instantBookOnly")) === "true" ? "true" : "",
    includeFull: parseBoolParam(params.get("includeFull")) === "true" ? "true" : "",
    minRating: parseMinRatingParam(params.get("minRating")),
    verifiedEmailOnly:
      (parseBoolParam(params.get("verifiedEmailOnly")) ||
        parseBoolParam(params.get("verifiedOnly"))) === "true"
        ? "true"
        : "",
    departureWindows: parseDepartureWindowsParam(params.getAll("departureWindows")),
    utcOffsetMinutes: parseUtcOffsetMinutesParam(params.get("utcOffsetMinutes")),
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
  if (filters.paymentMethod?.trim()) params.set("paymentMethod", filters.paymentMethod.trim());
  if (filters.petsAllowed?.trim()) params.set("petsAllowed", filters.petsAllowed.trim());
  if (filters.smokingAllowed?.trim()) params.set("smokingAllowed", filters.smokingAllowed.trim());
  if (filters.flexiblePickup?.trim()) params.set("flexiblePickup", filters.flexiblePickup.trim());
  if (filters.instantBookOnly === "true") params.set("instantBookOnly", "true");
  if (filters.includeFull === "true") params.set("includeFull", "true");
  if (filters.minRating?.trim()) params.set("minRating", filters.minRating.trim());
  if (filters.verifiedEmailOnly === "true") params.set("verifiedEmailOnly", "true");
  if (filters.departureWindows.length > 0) {
    for (const window of filters.departureWindows) {
      params.append("departureWindows", window);
    }
    const offset = filters.utcOffsetMinutes?.trim();
    if (offset) {
      params.set("utcOffsetMinutes", offset);
    }
  }
  if (hasOriginCorridor(filters)) {
    params.set("originLat", filters.originLat!.trim());
    params.set("originLng", filters.originLng!.trim());
  }
  if (hasDestCorridor(filters)) {
    params.set("destLat", filters.destLat!.trim());
    params.set("destLng", filters.destLng!.trim());
  }
  if (hasCorridorFilters(filters) && filters.maxDetourKm?.trim()) {
    params.set("maxDetourKm", filters.maxDetourKm.trim());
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

interface ActiveFilterChip {
  key: string;
  label: string;
  onDelete: () => void;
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
  const location = useLocation();
  const { auth } = useContext(AppContext);
  const [open, setOpen] = useState(() => hasSecondaryAdFilters(filters));
  const [draft, setDraft] = useState<AdFilterState>(filters);
  const labelByCoordsRef = useRef<Map<string, RouteCoordLabelEntry>>(new Map());
  const resolveCoordLabel = (latStr?: string, lngStr?: string, cityFallback?: string): string =>
    resolveRouteCoordLabel(latStr, lngStr, cityFallback, labelByCoordsRef.current);
  const [corridorOriginLabel, setCorridorOriginLabel] = useState(() =>
    resolveCoordLabel(filters.originLat, filters.originLng, filters.originCity)
  );
  const [corridorDestLabel, setCorridorDestLabel] = useState(() =>
    resolveCoordLabel(filters.destLat, filters.destLng, filters.destinationCity)
  );
  const [savingAlert, setSavingAlert] = useState(false);
  const [routeError, setRouteError] = useState(false);
  const [alertFeedback, setAlertFeedback] = useState<{
    severity: "success" | "warning" | "error";
    message: string;
  } | null>(null);

  useEffect(() => {
    setDraft(filters);
    setRouteError(false);
    setCorridorOriginLabel(
      resolveCoordLabel(filters.originLat, filters.originLng, filters.originCity)
    );
    setCorridorDestLabel(
      resolveCoordLabel(filters.destLat, filters.destLng, filters.destinationCity)
    );
  }, [filters]);

  const applyDraft = (next: AdFilterState) => {
    if (hasIdenticalRouteEndpoints(next)) {
      setRouteError(true);
      return;
    }
    setRouteError(false);
    onApply(next);
  };

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    applyDraft({ ...draft, page: 1 });
  };

  const handleReset = () => {
    setDraft({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy });
    setCorridorOriginLabel("");
    setCorridorDestLabel("");
    setRouteError(false);
    setAlertFeedback(null);
    onReset();
  };

  const resolveCityForAlert = (cityText: string, latStr?: string, lngStr?: string): string => {
    const lat = latStr?.trim() ?? "";
    const lng = lngStr?.trim() ?? "";
    const cachedCity = lat && lng ? labelByCoordsRef.current.get(`${lat},${lng}`)?.city : undefined;
    return resolveCityFromFiltersOrCoords(cityText, latStr, lngStr, cachedCity);
  };

  const handleSaveAlert = async () => {
    if (!auth.token) {
      navigate("/identity/login", { state: { from: location } });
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

    setSavingAlert(true);
    setAlertFeedback(null);
    const res = await AlertService.create(
      buildCreateAlertPayloadFromFilters(draft, adType ?? "Offer", originCity, destinationCity),
      auth.token
    );
    setSavingAlert(false);

    if (res.ok) {
      const matchCount = res.data?.matchingActiveCount ?? 0;
      setAlertFeedback({
        severity: "success",
        message:
          matchCount > 0
            ? t("ads.filter.alertSavedWithMatches", { count: matchCount })
            : t("ads.filter.alertSaved"),
      });
    } else {
      setAlertFeedback({
        severity: "error",
        message: res.messages?.filter(Boolean).join(" ") || t("ads.filter.alertSaveFailed"),
      });
    }
  };

  const handleTogglePreset = (side: "origin" | "dest", cityName: string) => {
    const toggled = toggleRouteCityPreset(draft, side, cityName, labelByCoordsRef.current);
    setDraft(toggled.next);
    setRouteError(false);
    if (side === "origin") {
      setCorridorOriginLabel(toggled.label);
    } else {
      setCorridorDestLabel(toggled.label);
    }
  };

  const handleRouteSuggestion = (side: "origin" | "dest", suggestion: GeocodeSuggestionModel) => {
    const applied = applyRouteSuggestion(draft, side, suggestion, labelByCoordsRef.current);
    if (!applied) return;
    setDraft(applied.next);
    setRouteError(false);
    if (side === "origin") {
      setCorridorOriginLabel(applied.label);
    } else {
      setCorridorDestLabel(applied.label);
    }
  };

  const handleRouteTextChange = (side: "origin" | "dest", text: string) => {
    setDraft((prev) => applyRouteTextChange(prev, side, text));
    setRouteError(false);
    if (side === "origin") {
      setCorridorOriginLabel("");
    } else {
      setCorridorDestLabel("");
    }
  };

  const handleSwapRoute = () => {
    const nextOriginLabel = corridorDestLabel || draft.destinationCity;
    const nextDestLabel = corridorOriginLabel || draft.originCity;
    setDraft((prev) => swapRouteEndpoints(prev));
    setRouteError(false);
    setCorridorOriginLabel(nextOriginLabel);
    setCorridorDestLabel(nextDestLabel);
  };

  const secondaryFilterCount = countActiveSecondaryFilters(filters);

  const activeChips = useMemo<ActiveFilterChip[]>(() => {
    const chips: ActiveFilterChip[] = [];
    const removePatch = (patch: Partial<AdFilterState>) => {
      onApply({ ...filters, ...patch, page: 1 });
    };

    const hasOriginCoords = hasOriginCorridor(filters);
    const hasDestCoords = hasDestCorridor(filters);

    if (!hasOriginCoords && filters.originCity.trim()) {
      chips.push({
        key: "originCity",
        label: `${t("ads.filter.originCity")}: ${filters.originCity.trim()}`,
        onDelete: () => removePatch({ originCity: "" }),
      });
    }
    if (!hasDestCoords && filters.destinationCity.trim()) {
      chips.push({
        key: "destinationCity",
        label: `${t("ads.filter.destinationCity")}: ${filters.destinationCity.trim()}`,
        onDelete: () => removePatch({ destinationCity: "" }),
      });
    }
    if (filters.fromDate.trim()) {
      chips.push({
        key: "fromDate",
        label: `${t("ads.filter.fromDate")}: ${filters.fromDate.trim()}`,
        onDelete: () => removePatch({ fromDate: "" }),
      });
    }
    if (filters.toDate.trim()) {
      chips.push({
        key: "toDate",
        label: `${t("ads.filter.toDate")}: ${filters.toDate.trim()}`,
        onDelete: () => removePatch({ toDate: "" }),
      });
    }
    if (filters.maxPrice.trim()) {
      chips.push({
        key: "maxPrice",
        label: `${t("ads.filter.maxPrice")}: ${filters.maxPrice.trim()}`,
        onDelete: () => removePatch({ maxPrice: "" }),
      });
    }
    if (filters.minSeats.trim()) {
      chips.push({
        key: "minSeats",
        label: `${t("ads.filter.minSeats")}: ${filters.minSeats.trim()}`,
        onDelete: () => removePatch({ minSeats: "" }),
      });
    }
    if (filters.luggageSize?.trim()) {
      const luggageKey = `ads.preferences.luggage${filters.luggageSize.trim()}`;
      chips.push({
        key: "luggageSize",
        label: t("ads.preferences.luggageChip", { size: t(luggageKey) }),
        onDelete: () => removePatch({ luggageSize: "" }),
      });
    }
    if (filters.paymentMethod?.trim()) {
      chips.push({
        key: "paymentMethod",
        label: t("ads.filter.paymentMethodChip", {
          method: formatPaymentMethodLabel(filters.paymentMethod.trim(), t),
        }),
        onDelete: () => removePatch({ paymentMethod: "" }),
      });
    }
    if (filters.petsAllowed?.trim()) {
      chips.push({
        key: "petsAllowed",
        label:
          filters.petsAllowed === "true"
            ? t("ads.preferences.petsAllowed")
            : t("ads.preferences.petsNotAllowed"),
        onDelete: () => removePatch({ petsAllowed: "" }),
      });
    }
    if (filters.smokingAllowed?.trim()) {
      chips.push({
        key: "smokingAllowed",
        label:
          filters.smokingAllowed === "true"
            ? t("ads.preferences.smokingAllowed")
            : t("ads.preferences.smokingNotAllowed"),
        onDelete: () => removePatch({ smokingAllowed: "" }),
      });
    }
    if (filters.flexiblePickup?.trim()) {
      chips.push({
        key: "flexiblePickup",
        label:
          filters.flexiblePickup === "true"
            ? t("ads.preferences.flexiblePickup")
            : t("ads.preferences.fixedPickup"),
        onDelete: () => removePatch({ flexiblePickup: "" }),
      });
    }
    if (filters.instantBookOnly === "true") {
      chips.push({
        key: "instantBookOnly",
        label: t("ads.instantBook.filterChip"),
        onDelete: () => removePatch({ instantBookOnly: "" }),
      });
    }
    if (filters.includeFull === "true") {
      chips.push({
        key: "includeFull",
        label: t("ads.filter.includeFullChip"),
        onDelete: () => removePatch({ includeFull: "" }),
      });
    }
    if (filters.minRating?.trim()) {
      chips.push({
        key: "minRating",
        label: t("ads.filter.minRatingChip", { rating: filters.minRating.trim() }),
        onDelete: () => removePatch({ minRating: "" }),
      });
    }
    if (filters.verifiedEmailOnly === "true") {
      chips.push({
        key: "verifiedEmailOnly",
        label: t("ads.filter.verifiedEmailOnlyChip"),
        onDelete: () => removePatch({ verifiedEmailOnly: "" }),
      });
    }
    for (const window of filters.departureWindows) {
      chips.push({
        key: `departureWindow-${window}`,
        label: t(DEPARTURE_WINDOW_LABELS[window].chipKey),
        onDelete: () => {
          const nextWindows = filters.departureWindows.filter((item) => item !== window);
          removePatch({
            departureWindows: nextWindows,
            utcOffsetMinutes: nextWindows.length > 0 ? filters.utcOffsetMinutes : "",
          });
        },
      });
    }
    if (hasCorridorFilters(filters)) {
      const originSet = hasOriginCorridor(filters);
      const destSet = hasDestCorridor(filters);
      const detourSuffix = filters.maxDetourKm?.trim() ? ` (${filters.maxDetourKm.trim()} km)` : "";
      let chipLabel: string;
      let clearCorridorPatch: Partial<AdFilterState>;
      if (originSet && destSet) {
        const originLabel = resolveCoordLabel(
          filters.originLat,
          filters.originLng,
          filters.originCity
        );
        const destLabel = resolveCoordLabel(
          filters.destLat,
          filters.destLng,
          filters.destinationCity
        );
        chipLabel = `${t("ads.filter.corridorChipPrefix")}: ${originLabel} → ${destLabel}${detourSuffix}`;
        clearCorridorPatch = {
          originCity: "",
          destinationCity: "",
          originLat: "",
          originLng: "",
          destLat: "",
          destLng: "",
          maxDetourKm: "",
        };
      } else if (originSet) {
        const originLabel = resolveCoordLabel(
          filters.originLat,
          filters.originLng,
          filters.originCity
        );
        chipLabel = t("ads.filter.corridorOriginOnlyChip", {
          origin: originLabel,
          detour: detourSuffix,
        });
        clearCorridorPatch = {
          originCity: "",
          originLat: "",
          originLng: "",
          maxDetourKm: "",
        };
      } else {
        const destLabel = resolveCoordLabel(
          filters.destLat,
          filters.destLng,
          filters.destinationCity
        );
        chipLabel = t("ads.filter.corridorDestOnlyChip", {
          dest: destLabel,
          detour: detourSuffix,
        });
        clearCorridorPatch = {
          destinationCity: "",
          destLat: "",
          destLng: "",
          maxDetourKm: "",
        };
      }
      chips.push({
        key: "corridor",
        label: chipLabel,
        onDelete: () => removePatch(clearCorridorPatch),
      });
    }

    return chips;
  }, [filters, onApply, t]);

  const resultUnit = t("common.result", { count: totalCount });

  return (
    <Box sx={{ mt: 2, mb: 2 }}>
      <Card variant="outlined" sx={{ mb: 1.5 }}>
        <CardContent sx={{ pb: "16px !important" }}>
          <Box component="form" onSubmit={handleSubmit}>
            <Grid container spacing={1.5} alignItems="flex-start">
              <RouteSearchFields
                idPrefix="filter-route"
                originCity={draft.originCity}
                destinationCity={draft.destinationCity}
                originLat={draft.originLat}
                originLng={draft.originLng}
                destLat={draft.destLat}
                destLng={draft.destLng}
                originDisplayLabel={corridorOriginLabel}
                destDisplayLabel={corridorDestLabel}
                originMdCols={3}
                destMdCols={3}
                destinationError={routeError}
                onOriginTextChange={(text) => handleRouteTextChange("origin", text)}
                onDestinationTextChange={(text) => handleRouteTextChange("dest", text)}
                onSelectOriginSuggestion={(s) => handleRouteSuggestion("origin", s)}
                onSelectDestinationSuggestion={(s) => handleRouteSuggestion("dest", s)}
                onClearOrigin={() => handleRouteTextChange("origin", "")}
                onClearDestination={() => handleRouteTextChange("dest", "")}
                onToggleOriginPreset={(city) => handleTogglePreset("origin", city)}
                onToggleDestinationPreset={(city) => handleTogglePreset("dest", city)}
                onSwap={handleSwapRoute}
              />
              <Grid item xs={12} sm={5} md={2}>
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
              <Grid item xs={12} sm={7} md>
                <Stack
                  direction="row"
                  spacing={1}
                  alignItems="center"
                  justifyContent={{ xs: "flex-start", md: "flex-end" }}
                  flexWrap="wrap"
                  useFlexGap
                >
                  <Button
                    type="submit"
                    variant="contained"
                    startIcon={<SearchIcon />}
                    sx={{ height: 40 }}
                  >
                    {t("common.search")}
                  </Button>
                  <Button
                    type="button"
                    variant="outlined"
                    startIcon={<TuneIcon />}
                    onClick={() => setOpen((prev) => !prev)}
                    aria-expanded={open}
                    sx={{ height: 40 }}
                  >
                    {t("ads.filter.moreFilters")}
                    {secondaryFilterCount > 0 ? (
                      <Box
                        component="span"
                        sx={{
                          ml: 0.75,
                          px: 0.75,
                          py: 0.1,
                          borderRadius: 10,
                          fontSize: "0.75rem",
                          fontWeight: 700,
                          bgcolor: "primary.main",
                          color: "primary.contrastText",
                          lineHeight: 1.4,
                        }}
                      >
                        {secondaryFilterCount}
                      </Box>
                    ) : null}
                  </Button>
                  <Button type="button" variant="text" onClick={handleReset} sx={{ height: 40 }}>
                    {t("common.reset")}
                  </Button>
                </Stack>
              </Grid>
            </Grid>

            {routeError ? (
              <Alert severity="error" sx={{ mt: 1.5 }}>
                {t("validation.sameOriginDestinationSearch")}
              </Alert>
            ) : null}

            {hasOriginCorridor(draft) !== hasDestCorridor(draft) ? (
              <Typography variant="caption" color="text.secondary" display="block" sx={{ mt: 1 }}>
                {t("ads.filter.corridorSingleSidedActive", {
                  point: hasOriginCorridor(draft) ? corridorOriginLabel : corridorDestLabel,
                })}
              </Typography>
            ) : null}

            <Collapse in={open} unmountOnExit>
              <Divider sx={{ my: 2 }} />

              <Grid container spacing={2}>
                <Grid item xs={12} sm={6} md={3}>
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
                <Grid item xs={12} sm={6} md={2.5}>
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
                <Grid item xs={12} sm={4} md={2}>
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
                <Grid item xs={12} sm={4} md={2.5}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="filter-min-rating-label">
                      {t("ads.filter.minRatingLabel")}
                    </InputLabel>
                    <Select
                      labelId="filter-min-rating-label"
                      id="filter-min-rating-select"
                      label={t("ads.filter.minRatingLabel")}
                      value={draft.minRating ?? ""}
                      onChange={(e) => setDraft((prev) => ({ ...prev, minRating: e.target.value }))}
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.anyRating")}</em>
                      </MenuItem>
                      {MIN_RATING_OPTIONS.map((rating) => (
                        <MenuItem key={rating} value={rating}>
                          {t("ads.filter.minRatingOption", { rating })}
                        </MenuItem>
                      ))}
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={4} md={2}>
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
                {adType !== "Need" ? (
                  <Grid item xs={12} sm={6} md={3}>
                    <FormControl size="small" fullWidth>
                      <InputLabel id="filter-payment-method-label">
                        {t("ads.filter.paymentMethodLabel")}
                      </InputLabel>
                      <Select
                        labelId="filter-payment-method-label"
                        id="filter-payment-method-select"
                        label={t("ads.filter.paymentMethodLabel")}
                        value={draft.paymentMethod ?? ""}
                        onChange={(e) =>
                          setDraft((prev) => ({ ...prev, paymentMethod: e.target.value }))
                        }
                      >
                        <MenuItem value="">
                          <em>{t("ads.filter.anyOption")}</em>
                        </MenuItem>
                        <MenuItem value="Cash">{t("ads.payment.cash")}</MenuItem>
                        <MenuItem value="BankTransfer">{t("ads.payment.bankTransfer")}</MenuItem>
                      </Select>
                    </FormControl>
                  </Grid>
                ) : null}
              </Grid>
            </Collapse>

            <Box sx={{ mt: 1.5 }}>
              <DepartureTimeWindowChips
                selected={filters.departureWindows}
                onToggle={(window) => {
                  const nextWindows = toggleDepartureWindow(filters.departureWindows, window);
                  const nextOffset =
                    nextWindows.length > 0
                      ? filters.utcOffsetMinutes?.trim() || String(getLocalUtcOffsetMinutes())
                      : "";
                  applyDraft({
                    ...draft,
                    departureWindows: nextWindows,
                    utcOffsetMinutes: nextOffset,
                    page: 1,
                  });
                }}
              />
            </Box>

            {adType ? (
              <Box
                sx={{
                  mt: 1.5,
                  display: "flex",
                  justifyContent: "flex-start",
                  alignItems: "center",
                  flexWrap: "wrap",
                  gap: 1,
                }}
              >
                {adType === "Offer" ? (
                  <>
                    <Chip
                      clickable
                      size="small"
                      icon={<BoltRoundedIcon fontSize="small" />}
                      label={t("ads.instantBook.filterToggle")}
                      color={filters.instantBookOnly === "true" ? "success" : "default"}
                      variant={filters.instantBookOnly === "true" ? "filled" : "outlined"}
                      aria-pressed={filters.instantBookOnly === "true"}
                      onClick={() => {
                        const nextValue = filters.instantBookOnly === "true" ? "" : "true";
                        applyDraft({ ...draft, instantBookOnly: nextValue, page: 1 });
                      }}
                    />
                    <Chip
                      clickable
                      size="small"
                      label={t("ads.filter.includeFullToggle")}
                      color={filters.includeFull === "true" ? "primary" : "default"}
                      variant={filters.includeFull === "true" ? "filled" : "outlined"}
                      aria-pressed={filters.includeFull === "true"}
                      onClick={() => {
                        const nextValue = filters.includeFull === "true" ? "" : "true";
                        applyDraft({ ...draft, includeFull: nextValue, page: 1 });
                      }}
                    />
                  </>
                ) : null}
                <Chip
                  clickable
                  size="small"
                  icon={<VerifiedIcon fontSize="small" />}
                  label={t("ads.filter.verifiedEmailOnlyToggle")}
                  color={filters.verifiedEmailOnly === "true" ? "success" : "default"}
                  variant={filters.verifiedEmailOnly === "true" ? "filled" : "outlined"}
                  aria-pressed={filters.verifiedEmailOnly === "true"}
                  onClick={() => {
                    const nextValue = filters.verifiedEmailOnly === "true" ? "" : "true";
                    applyDraft({ ...draft, verifiedEmailOnly: nextValue, page: 1 });
                  }}
                />
                <Button
                  type="button"
                  size="small"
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
              </Box>
            ) : null}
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
              sx={{ mt: 1.5 }}
            >
              {alertFeedback.message}
            </Alert>
          ) : null}
        </CardContent>
      </Card>

      {activeChips.length > 0 ? (
        <Stack
          direction="row"
          spacing={1}
          flexWrap="wrap"
          useFlexGap
          alignItems="center"
          aria-label={t("ads.filter.activeFiltersAria")}
          sx={{ mb: 1.5 }}
        >
          {activeChips.map((chip) => (
            <Chip
              key={chip.key}
              label={chip.label}
              size="small"
              variant="outlined"
              color="primary"
              onDelete={chip.onDelete}
            />
          ))}
          {activeChips.length > 1 ? (
            <Button size="small" variant="text" onClick={handleReset}>
              {t("ads.filter.clearAll")}
            </Button>
          ) : null}
        </Stack>
      ) : null}

      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "stretch", sm: "center" }}
        spacing={1.5}
      >
        <Box>
          {!loading && !hasError ? (
            <Typography variant="body2" color="text.secondary">
              {t("ads.filter.foundCount", { count: totalCount, unit: resultUnit })}
            </Typography>
          ) : null}
        </Box>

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
    </Box>
  );
};

export default AdFilterBar;
