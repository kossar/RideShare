import SearchIcon from "@mui/icons-material/Search";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Grid,
  Stack,
  TextField,
  ToggleButton,
  ToggleButtonGroup,
} from "@mui/material";
import { FormEvent, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import type { DepartureTimeWindow, GeocodeSuggestionModel } from "../../api/types";
import {
  getLocalUtcOffsetMinutes,
  toggleDepartureWindow,
} from "../../helpers/departureWindowHelpers";
import {
  applyRouteSuggestion,
  applyRouteTextChange,
  hasIdenticalRouteEndpoints,
  RouteCoordLabelEntry,
  RouteEndpointFields,
  swapRouteEndpoints,
  toggleRouteCityPreset,
} from "../../helpers/routeSearchHelpers";
import DepartureTimeWindowChips from "../ads/DepartureTimeWindowChips";
import RouteSearchFields from "../ads/RouteSearchFields";

const INITIAL_ROUTE: RouteEndpointFields = {
  originCity: "",
  destinationCity: "",
  originLat: "",
  originLng: "",
  destLat: "",
  destLng: "",
};

const HomeSearchBar = () => {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [adMode, setAdMode] = useState<"offer" | "need">("offer");
  const [route, setRoute] = useState<RouteEndpointFields>(INITIAL_ROUTE);
  const [originLabel, setOriginLabel] = useState("");
  const [destLabel, setDestLabel] = useState("");
  const [searchDate, setSearchDate] = useState("");
  const [departureWindows, setDepartureWindows] = useState<DepartureTimeWindow[]>([]);
  const [routeError, setRouteError] = useState(false);
  const labelByCoordsRef = useRef<Map<string, RouteCoordLabelEntry>>(new Map());

  const handleSelectSuggestion = (side: "origin" | "dest", suggestion: GeocodeSuggestionModel) => {
    const applied = applyRouteSuggestion(route, side, suggestion, labelByCoordsRef.current);
    if (!applied) return;
    setRoute(applied.next);
    setRouteError(false);
    if (side === "origin") {
      setOriginLabel(applied.label);
    } else {
      setDestLabel(applied.label);
    }
  };

  const handleTogglePreset = (side: "origin" | "dest", cityName: string) => {
    const toggled = toggleRouteCityPreset(route, side, cityName, labelByCoordsRef.current);
    setRoute(toggled.next);
    setRouteError(false);
    if (side === "origin") {
      setOriginLabel(toggled.label);
    } else {
      setDestLabel(toggled.label);
    }
  };

  const handleTextChange = (side: "origin" | "dest", text: string) => {
    setRoute((prev) => applyRouteTextChange(prev, side, text));
    setRouteError(false);
    if (side === "origin") {
      setOriginLabel("");
    } else {
      setDestLabel("");
    }
  };

  const handleSwap = () => {
    const nextOriginLabel = destLabel || route.destinationCity;
    const nextDestLabel = originLabel || route.originCity;
    setRoute((prev) => swapRouteEndpoints(prev));
    setRouteError(false);
    setOriginLabel(nextOriginLabel);
    setDestLabel(nextDestLabel);
  };

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    if (hasIdenticalRouteEndpoints(route)) {
      setRouteError(true);
      return;
    }
    setRouteError(false);
    const params = new URLSearchParams();
    if (route.originCity.trim()) params.set("originCity", route.originCity.trim());
    if (route.destinationCity.trim()) params.set("destinationCity", route.destinationCity.trim());
    if (route.originLat?.trim() && route.originLng?.trim()) {
      params.set("originLat", route.originLat.trim());
      params.set("originLng", route.originLng.trim());
    }
    if (route.destLat?.trim() && route.destLng?.trim()) {
      params.set("destLat", route.destLat.trim());
      params.set("destLng", route.destLng.trim());
    }
    if (searchDate.trim()) {
      params.set("fromDate", searchDate.trim());
      params.set("toDate", searchDate.trim());
    }
    if (departureWindows.length > 0) {
      for (const window of departureWindows) {
        params.append("departureWindows", window);
      }
      params.set("utcOffsetMinutes", String(getLocalUtcOffsetMinutes()));
    }

    const basePath = adMode === "offer" ? "/transportoffers" : "/transportneeds";
    const query = params.toString();
    navigate(query ? `${basePath}?${query}` : basePath);
  };

  return (
    <Card variant="outlined" sx={{ mb: 3 }}>
      <CardContent>
        <Box component="form" onSubmit={handleSubmit}>
          <Stack
            direction={{ xs: "column", sm: "row" }}
            justifyContent="space-between"
            alignItems={{ xs: "stretch", sm: "center" }}
            spacing={1.5}
            sx={{ mb: 2 }}
          >
            <ToggleButtonGroup
              exclusive
              size="small"
              value={adMode}
              onChange={(_, next: "offer" | "need" | null) => {
                if (next) setAdMode(next);
              }}
              aria-label={t("home.searchTypeAria")}
            >
              <ToggleButton value="offer">{t("nav.offers")}</ToggleButton>
              <ToggleButton value="need">{t("nav.needs")}</ToggleButton>
            </ToggleButtonGroup>

            <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
              <Button
                size="small"
                variant="outlined"
                color="info"
                component={RouterLink}
                to="/transportoffers/create"
              >
                {t("ads.offersCta")}
              </Button>
              <Button
                size="small"
                variant="outlined"
                color="primary"
                component={RouterLink}
                to="/transportneeds/create"
              >
                {t("ads.needsCta")}
              </Button>
            </Stack>
          </Stack>

          <Grid container spacing={1.5} alignItems="flex-start">
            <RouteSearchFields
              idPrefix="home-route"
              originCity={route.originCity}
              destinationCity={route.destinationCity}
              originLat={route.originLat}
              originLng={route.originLng}
              destLat={route.destLat}
              destLng={route.destLng}
              originDisplayLabel={originLabel}
              destDisplayLabel={destLabel}
              originMdCols={3.5}
              destMdCols={3.5}
              destinationError={routeError}
              onOriginTextChange={(text) => handleTextChange("origin", text)}
              onDestinationTextChange={(text) => handleTextChange("dest", text)}
              onSelectOriginSuggestion={(s) => handleSelectSuggestion("origin", s)}
              onSelectDestinationSuggestion={(s) => handleSelectSuggestion("dest", s)}
              onClearOrigin={() => handleTextChange("origin", "")}
              onClearDestination={() => handleTextChange("dest", "")}
              onToggleOriginPreset={(city) => handleTogglePreset("origin", city)}
              onToggleDestinationPreset={(city) => handleTogglePreset("dest", city)}
              onSwap={handleSwap}
            />
            <Grid item xs={12} sm={6} md={2}>
              <TextField
                label={t("home.searchDate")}
                type="date"
                size="small"
                fullWidth
                InputLabelProps={{ shrink: true }}
                value={searchDate}
                onChange={(e) => setSearchDate(e.target.value)}
              />
            </Grid>
            <Grid item xs={12} sm={6} md>
              <Button
                type="submit"
                variant="contained"
                fullWidth
                startIcon={<SearchIcon />}
                sx={{ height: 40 }}
              >
                {t("common.search")}
              </Button>
            </Grid>
          </Grid>
          <Box sx={{ mt: 1.5 }}>
            <DepartureTimeWindowChips
              selected={departureWindows}
              onToggle={(window) =>
                setDepartureWindows((prev) => toggleDepartureWindow(prev, window))
              }
            />
          </Box>
          {routeError ? (
            <Alert severity="error" sx={{ mt: 1.5 }}>
              {t("validation.sameOriginDestinationSearch")}
            </Alert>
          ) : null}
        </Box>
      </CardContent>
    </Card>
  );
};

export default HomeSearchBar;
