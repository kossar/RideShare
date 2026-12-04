import {
  Box,
  Button,
  Card,
  CardContent,
  Collapse,
  FormControl,
  Grid,
  InputLabel,
  MenuItem,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { FormEvent, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

export type AdSortOption = "newest" | "startAtAsc" | "priceAsc" | "priceDesc";

export interface AdFilterState {
  originCity: string;
  destinationCity: string;
  fromDate: string;
  toDate: string;
  maxPrice: string;
  minSeats: string;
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
  sortBy: "newest",
  page: 1,
};

export function hasActiveAdFilters(filters: AdFilterState): boolean {
  return Boolean(
    filters.originCity ||
    filters.destinationCity ||
    filters.fromDate ||
    filters.toDate ||
    filters.maxPrice ||
    filters.minSeats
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
  if (filters.sortBy && filters.sortBy !== "newest") params.set("sortBy", filters.sortBy);
  return `${baseEndpoint}?${params.toString()}`;
}

export interface AdFilterBarProps {
  filters: AdFilterState;
  totalCount: number;
  loading: boolean;
  hasError?: boolean;
  onApply: (next: AdFilterState) => void;
  onReset: () => void;
  onSortChange: (sortBy: AdSortOption) => void;
}

const AdFilterBar = ({
  filters,
  totalCount,
  loading,
  hasError = false,
  onApply,
  onReset,
  onSortChange,
}: AdFilterBarProps) => {
  const { t } = useTranslation();
  const [open, setOpen] = useState(() => hasActiveAdFilters(filters));
  const [draft, setDraft] = useState<AdFilterState>(filters);

  useEffect(() => {
    setDraft(filters);
  }, [filters]);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    onApply({ ...draft, page: 1 });
  };

  const handleReset = () => {
    setDraft({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy });
    onReset();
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

              <Stack direction="row" spacing={1.5} justifyContent="flex-end" sx={{ mt: 2 }}>
                <Button type="button" variant="outlined" onClick={handleReset}>
                  {t("common.reset")}
                </Button>
                <Button type="submit" variant="contained">
                  {t("common.search")}
                </Button>
              </Stack>
            </Box>
          </CardContent>
        </Card>
      </Collapse>
    </Box>
  );
};

export default AdFilterBar;
