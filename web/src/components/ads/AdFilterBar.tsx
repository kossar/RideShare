import { NotificationsActiveOutlined as AlertIcon } from "@mui/icons-material";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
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
import { FormEvent, useContext, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import { AppContext } from "../../context/AppContext";
import { ESTONIAN_CITIES, findCityNameByCoords } from "../../helpers/estonianCities";
import { AlertService } from "../../services/AlertService";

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
  sortBy: AdSortOption;
  page: number;
}

const VALID_SORTS: readonly AdSortOption[] = ["newest", "startAtAsc", "priceAsc", "priceDesc"];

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
    hasCorridorFilters(filters)
  );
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
    sortBy,
    page,
  };
}

export function toAdSearchParams(filters: AdFilterState): URLSearchParams {
  const params = new URLSearchParams();
  if (filters.originCity.trim()) params.set("originCity", filters.originCity.trim());
  if (filters.destinationCity.trim()) params.set("destinationCity", filters.destinationCity.trim());
  if (filters.fromDate.trim()) params.set("fromDate", filters.fromDate.trim());
  if (filters.toDate.trim()) params.set("toDate", filters.toDate.trim());
  if (filters.maxPrice.trim()) params.set("maxPrice", filters.maxPrice.trim());
  if (filters.minSeats.trim()) params.set("minSeats", filters.minSeats.trim());
  if (hasCorridorFilters(filters)) {
    params.set("originLat", filters.originLat!.trim());
    params.set("originLng", filters.originLng!.trim());
    params.set("destLat", filters.destLat!.trim());
    params.set("destLng", filters.destLng!.trim());
    if (filters.maxDetourKm?.trim()) params.set("maxDetourKm", filters.maxDetourKm.trim());
  }
  if (filters.sortBy && filters.sortBy !== "newest") params.set("sortBy", filters.sortBy);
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
  if (filters.originCity.trim()) params.set("originCity", filters.originCity.trim());
  if (filters.destinationCity.trim()) params.set("destinationCity", filters.destinationCity.trim());
  if (filters.fromDate.trim()) params.set("fromDate", filters.fromDate.trim());
  if (filters.toDate.trim()) params.set("toDate", filters.toDate.trim());
  if (filters.maxPrice.trim()) params.set("maxPrice", filters.maxPrice.trim());
  if (filters.minSeats.trim()) params.set("minSeats", filters.minSeats.trim());
  if (hasCorridorFilters(filters)) {
    params.set("originLat", filters.originLat!.trim());
    params.set("originLng", filters.originLng!.trim());
    params.set("destLat", filters.destLat!.trim());
    params.set("destLng", filters.destLng!.trim());
    if (filters.maxDetourKm?.trim()) params.set("maxDetourKm", filters.maxDetourKm.trim());
  }
  if (filters.sortBy && filters.sortBy !== "newest") params.set("sortBy", filters.sortBy);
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
  const [savingAlert, setSavingAlert] = useState(false);
  const [alertFeedback, setAlertFeedback] = useState<{
    severity: "success" | "warning" | "error";
    message: string;
  } | null>(null);

  useEffect(() => {
    setDraft(filters);
  }, [filters]);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    onApply({ ...draft, page: 1 });
  };

  const handleReset = () => {
    setDraft({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy });
    setAlertFeedback(null);
    onReset();
  };

  const handleSaveAlert = async () => {
    if (!auth.token) {
      navigate("/login");
      return;
    }

    const originCity =
      draft.originCity.trim() || findCityNameByCoords(draft.originLat ?? "", draft.originLng ?? "");
    const destinationCity =
      draft.destinationCity.trim() ||
      findCityNameByCoords(draft.destLat ?? "", draft.destLng ?? "");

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

  const handleCorridorOriginChange = (cityName: string) => {
    const found = ESTONIAN_CITIES.find((c) => c.name === cityName);
    setDraft((prev) => ({
      ...prev,
      originLat: found ? String(found.lat) : "",
      originLng: found ? String(found.lng) : "",
    }));
  };

  const handleCorridorDestChange = (cityName: string) => {
    const found = ESTONIAN_CITIES.find((c) => c.name === cityName);
    setDraft((prev) => ({
      ...prev,
      destLat: found ? String(found.lat) : "",
      destLng: found ? String(found.lng) : "",
    }));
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

      <Collapse in={open}>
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
                {t("ads.filter.corridorTitle")}
              </Typography>
              <Grid container spacing={2}>
                <Grid item xs={12} sm={4}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="corridor-origin-label">
                      {t("ads.filter.corridorOrigin")}
                    </InputLabel>
                    <Select
                      labelId="corridor-origin-label"
                      id="corridor-origin-select"
                      label={t("ads.filter.corridorOrigin")}
                      value={selectedCorridorOrigin}
                      onChange={(e) => handleCorridorOriginChange(e.target.value)}
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.corridorSelectCity")}</em>
                      </MenuItem>
                      {ESTONIAN_CITIES.map((city) => (
                        <MenuItem key={city.name} value={city.name}>
                          {city.name}
                        </MenuItem>
                      ))}
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={4}>
                  <FormControl size="small" fullWidth>
                    <InputLabel id="corridor-dest-label">
                      {t("ads.filter.corridorDestination")}
                    </InputLabel>
                    <Select
                      labelId="corridor-dest-label"
                      id="corridor-dest-select"
                      label={t("ads.filter.corridorDestination")}
                      value={selectedCorridorDest}
                      onChange={(e) => handleCorridorDestChange(e.target.value)}
                    >
                      <MenuItem value="">
                        <em>{t("ads.filter.corridorSelectCity")}</em>
                      </MenuItem>
                      {ESTONIAN_CITIES.map((city) => (
                        <MenuItem key={city.name} value={city.name}>
                          {city.name}
                        </MenuItem>
                      ))}
                    </Select>
                  </FormControl>
                </Grid>
                <Grid item xs={12} sm={4}>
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
