import MapRoundedIcon from "@mui/icons-material/MapRounded";
import NotificationsActiveOutlinedIcon from "@mui/icons-material/NotificationsActiveOutlined";
import ViewListRoundedIcon from "@mui/icons-material/ViewListRounded";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CircularProgress,
  Container,
  Grid,
  Pagination,
  Skeleton,
  Stack,
  ToggleButton,
  ToggleButtonGroup,
  Typography,
  useMediaQuery,
} from "@mui/material";
import { useTheme, type Theme } from "@mui/material/styles";
import type { SystemStyleObject } from "@mui/system";
import { lazy, Suspense, useCallback, useContext, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useLocation, useNavigate, useSearchParams } from "react-router-dom";
import AdPageHeading from "../../components/AdPageHeading";
import AdFilterBar, {
  AdFilterState,
  AdSortOption,
  buildAdListEndpoint,
  EMPTY_AD_FILTERS,
  hasCorridorFilters,
  hasDestCorridor,
  hasOriginCorridor,
  parseAdFiltersFromSearchParams,
  toAdSearchParams,
} from "../../components/ads/AdFilterBar";
import CardContainer from "../../components/card/CardContainer";
import type { CorridorLine } from "../../components/map/RideMapView";
import type { TransportAdListModel } from "../../api/types";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import {
  buildCreateAlertPayloadFromFilters,
  resolveCityFromFiltersOrCoords,
} from "../../helpers/alertHelpers";
import { buildAdDetailPath } from "../../helpers/multiStopHelpers";
import { AlertService } from "../../services/AlertService";
import { BaseService } from "../../services/BaseService";

const RideMapView = lazy(() => import("../../components/map/RideMapView"));

const PAGE_SIZE = 10;

function getMobilePanelTransitionSx(active: boolean, theme: Theme): SystemStyleObject<Theme> {
  return {
    opacity: { xs: active ? 1 : 0, md: 1 },
    transform: { xs: active ? "translateY(0)" : "translateY(8px)", md: "none" },
    height: { xs: active ? "auto" : 0, md: "auto" },
    overflow: { xs: active ? "visible" : "hidden", md: "visible" },
    visibility: { xs: active ? "visible" : "hidden", md: "visible" },
    pointerEvents: { xs: active ? "auto" : "none", md: "auto" },
    pt: { xs: active ? undefined : "0 !important", md: undefined },
    transition: theme.transitions.create(["opacity", "transform"], {
      duration: theme.transitions.duration.short,
    }),
    "@media (prefers-reduced-motion: reduce)": {
      transition: "none",
    },
  };
}

export interface TransportAdsIndexProps {
  type: "need" | "offer";
}

const TransportAdsIndex = ({ type }: TransportAdsIndexProps) => {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const location = useLocation();
  const theme = useTheme();
  const isDesktop = useMediaQuery(theme.breakpoints.up("md"));
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();
  const [ads, setAds] = useState<TransportAdListModel[]>([]);
  const [totalPages, setTotalPages] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);
  const [selectedAdId, setSelectedAdId] = useState<string | null>(null);
  const [hoveredAdId, setHoveredAdId] = useState<string | null>(null);
  const [focusTick, setFocusTick] = useState(0);
  const [mobileView, setMobileView] = useState<"list" | "map">("list");
  const [savingZeroAlert, setSavingZeroAlert] = useState(false);
  const [zeroAlertFeedback, setZeroAlertFeedback] = useState<{
    severity: "success" | "warning" | "error";
    message: string;
  } | null>(null);

  const isNeed = type === "need";
  const apiEndpoint = isNeed ? CTransportNeeds : CTransportOffers;
  const basePath = isNeed ? "/transportneeds" : "/transportoffers";

  const filters = useMemo(() => parseAdFiltersFromSearchParams(searchParams), [searchParams]);

  const corridor = useMemo<CorridorLine | null>(() => {
    if (!hasCorridorFilters(filters)) return null;
    const originLat = hasOriginCorridor(filters) ? Number.parseFloat(filters.originLat!) : null;
    const originLng = hasOriginCorridor(filters) ? Number.parseFloat(filters.originLng!) : null;
    const destLat = hasDestCorridor(filters) ? Number.parseFloat(filters.destLat!) : null;
    const destLng = hasDestCorridor(filters) ? Number.parseFloat(filters.destLng!) : null;
    const validOrigin =
      originLat !== null &&
      originLng !== null &&
      Number.isFinite(originLat) &&
      Number.isFinite(originLng);
    const validDest =
      destLat !== null && destLng !== null && Number.isFinite(destLat) && Number.isFinite(destLng);
    if (!validOrigin && !validDest) {
      return null;
    }
    return {
      originLat: validOrigin ? originLat : null,
      originLng: validOrigin ? originLng : null,
      destLat: validDest ? destLat : null,
      destLng: validDest ? destLng : null,
    };
  }, [filters]);

  const updateFilters = useCallback(
    (next: AdFilterState) => {
      setSearchParams(toAdSearchParams(next));
    },
    [setSearchParams]
  );

  useEffect(() => {
    setZeroAlertFeedback(null);
  }, [filters, type]);

  const handleZeroResultAlertCapture = async () => {
    if (!auth.token) {
      navigate("/identity/login", { state: { from: location } });
      return;
    }

    const originCity = resolveCityFromFiltersOrCoords(
      filters.originCity,
      filters.originLat,
      filters.originLng
    );
    const destinationCity = resolveCityFromFiltersOrCoords(
      filters.destinationCity,
      filters.destLat,
      filters.destLng
    );

    if (!originCity && !destinationCity) {
      setZeroAlertFeedback({
        severity: "warning",
        message: t("ads.filter.alertRequiresCity"),
      });
      return;
    }

    setSavingZeroAlert(true);
    setZeroAlertFeedback(null);
    const payload = buildCreateAlertPayloadFromFilters(
      filters,
      isNeed ? "Need" : "Offer",
      originCity,
      destinationCity
    );
    const res = await AlertService.create(payload, auth.token);
    setSavingZeroAlert(false);

    if (res.ok) {
      const matchCount = res.data?.matchingActiveCount ?? 0;
      setZeroAlertFeedback({
        severity: "success",
        message:
          matchCount > 0
            ? t("ads.filter.alertSavedWithMatches", { count: matchCount })
            : t("ads.filter.alertSaved"),
      });
    } else {
      setZeroAlertFeedback({
        severity: "error",
        message: res.messages?.filter(Boolean).join(" ") || t("ads.filter.alertSaveFailed"),
      });
    }
  };

  useEffect(() => {
    const controller = new AbortController();
    const loadData = async () => {
      setLoading(true);
      setLoadError(null);
      const endpoint = buildAdListEndpoint(apiEndpoint, filters, PAGE_SIZE);
      const result = await BaseService.getPaged<TransportAdListModel>(
        endpoint,
        auth.token,
        controller.signal
      );
      if (controller.signal.aborted || result.aborted) {
        return;
      }
      if (result.ok && result.data) {
        const nextTotalPages = Math.max(1, result.data.totalPages);
        if (result.data.totalPages > 0 && filters.page > result.data.totalPages) {
          setSearchParams(toAdSearchParams({ ...filters, page: result.data.totalPages }), {
            replace: true,
          });
          return;
        }
        setAds(result.data.items);
        setHoveredAdId(null);
        setTotalPages(nextTotalPages);
        setTotalCount(result.data.totalCount);
      } else {
        setLoadError(result.messages?.filter(Boolean).join(" ") || "");
      }
      setLoading(false);
    };

    void loadData();
    return () => {
      controller.abort();
    };
  }, [apiEndpoint, auth.token, filters, reloadTick, connectivityRetryTick, setSearchParams]);

  return (
    <Container maxWidth="xl" component="div" sx={{ mb: 4 }}>
      <AdPageHeading
        title={isNeed ? t("ads.needsTitle") : t("ads.offersTitle")}
        buttonName={isNeed ? t("ads.needsCta") : t("ads.offersCta")}
        uri={`${basePath}/create`}
      />
      <AdFilterBar
        adType={isNeed ? "Need" : "Offer"}
        filters={filters}
        totalCount={totalCount}
        loading={loading}
        hasError={loadError !== null}
        onApply={updateFilters}
        onReset={() => updateFilters({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy })}
        onSortChange={(sortBy: AdSortOption) => updateFilters({ ...filters, sortBy, page: 1 })}
      />

      {/* Mobile List / Map toggle */}
      <Box sx={{ display: { xs: "flex", md: "none" }, justifyContent: "center", mb: 2 }}>
        <ToggleButtonGroup
          value={mobileView}
          exclusive
          size="small"
          onChange={(_, next: "list" | "map" | null) => {
            if (next) setMobileView(next);
          }}
          aria-label={t("ads.map.ariaLabel")}
        >
          <ToggleButton value="list">
            <ViewListRoundedIcon fontSize="small" sx={{ mr: 0.75 }} />
            {t("ads.map.listView")}
          </ToggleButton>
          <ToggleButton value="map">
            <MapRoundedIcon fontSize="small" sx={{ mr: 0.75 }} />
            {t("ads.map.mapView")}
          </ToggleButton>
        </ToggleButtonGroup>
      </Box>

      <Grid container spacing={3} alignItems="flex-start">
        <Grid item xs={12} md={5} sx={getMobilePanelTransitionSx(mobileView === "list", theme)}>
          {loading ? (
            <Box sx={{ mt: 2, display: "flex", flexDirection: "column", gap: 2 }}>
              <Skeleton variant="rounded" height={120} />
              <Skeleton variant="rounded" height={120} />
            </Box>
          ) : loadError !== null ? (
            serverUnreachable ? null : (
              <Alert
                severity="error"
                sx={{ mt: 2 }}
                action={
                  <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
                    {t("common.retry")}
                  </Button>
                }
              >
                {loadError || (isNeed ? t("ads.loadNeedsFailed") : t("ads.loadOffersFailed"))}
              </Alert>
            )
          ) : ads.length === 0 ? (
            <Card variant="outlined" sx={{ mt: 2 }}>
              <CardContent>
                <Stack spacing={1.5} alignItems="flex-start">
                  <Typography variant="subtitle1" fontWeight={600}>
                    {isNeed ? t("ads.noNeedsFound") : t("ads.noOffersFound")}
                  </Typography>
                  <Typography variant="body2" color="text.secondary">
                    {t("ads.zeroResultsAlertHint")}
                  </Typography>
                  <Button
                    variant="contained"
                    color="secondary"
                    size="small"
                    startIcon={
                      savingZeroAlert ? (
                        <CircularProgress size={16} color="inherit" />
                      ) : (
                        <NotificationsActiveOutlinedIcon />
                      )
                    }
                    disabled={savingZeroAlert || zeroAlertFeedback?.severity === "success"}
                    onClick={() => void handleZeroResultAlertCapture()}
                  >
                    {t("ads.notifyMeWhenMatches")}
                  </Button>
                  {zeroAlertFeedback ? (
                    <Alert
                      severity={zeroAlertFeedback.severity}
                      onClose={() => setZeroAlertFeedback(null)}
                      sx={{ width: "100%" }}
                      action={
                        zeroAlertFeedback.severity === "success" ? (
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
                    >
                      {zeroAlertFeedback.message}
                    </Alert>
                  ) : null}
                </Stack>
              </CardContent>
            </Card>
          ) : (
            <>
              {ads.map((ad) => (
                <CardContainer
                  key={ad.id}
                  transportAd={ad}
                  selected={selectedAdId === ad.id}
                  hovered={hoveredAdId === ad.id}
                  onSelect={() => {
                    if (!ad.id) return;
                    if (!isDesktop && mobileView === "list") {
                      navigate(buildAdDetailPath(ad));
                      return;
                    }
                    setSelectedAdId(ad.id);
                    setFocusTick((n) => n + 1);
                  }}
                  onHoverStart={() => ad.id && setHoveredAdId(ad.id)}
                  onHoverEnd={() => setHoveredAdId((curr) => (curr === ad.id ? null : curr))}
                />
              ))}
              {totalPages > 1 && (
                <Box sx={{ display: "flex", justifyContent: "center", my: 3 }}>
                  <Pagination
                    count={totalPages}
                    page={filters.page}
                    onChange={(_, nextPage) => updateFilters({ ...filters, page: nextPage })}
                    color="primary"
                  />
                </Box>
              )}
            </>
          )}
        </Grid>

        <Grid
          item
          xs={12}
          md={7}
          sx={{
            ...getMobilePanelTransitionSx(mobileView === "map", theme),
            position: { md: "sticky" },
            top: { md: 84 },
          }}
        >
          <Suspense fallback={<Skeleton variant="rounded" height={420} />}>
            <RideMapView
              items={ads}
              selectedAdId={selectedAdId}
              hoveredAdId={hoveredAdId}
              focusTick={focusTick}
              onSelectAd={setSelectedAdId}
              onOpenAd={(item) => navigate(buildAdDetailPath(item))}
              corridor={corridor}
              visible={isDesktop || mobileView === "map"}
            />
          </Suspense>
        </Grid>
      </Grid>
    </Container>
  );
};

export default TransportAdsIndex;
