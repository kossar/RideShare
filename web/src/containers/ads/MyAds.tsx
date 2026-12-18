import AddIcon from "@mui/icons-material/Add";
import CalendarMonthIcon from "@mui/icons-material/CalendarMonth";
import ChatIcon from "@mui/icons-material/ChatBubbleOutline";
import DeleteSweepIcon from "@mui/icons-material/DeleteSweep";
import DirectionsCarIcon from "@mui/icons-material/DirectionsCar";
import EditCalendarIcon from "@mui/icons-material/EditCalendar";
import MoreVertIcon from "@mui/icons-material/MoreVert";
import PersonIcon from "@mui/icons-material/Person";
import RepeatIcon from "@mui/icons-material/Repeat";
import ReplayIcon from "@mui/icons-material/Replay";
import SwapHorizIcon from "@mui/icons-material/SwapHoriz";
import {
  Alert,
  Box,
  Button,
  Card,
  CardActions,
  CardContent,
  Chip,
  CircularProgress,
  Container,
  Grid,
  IconButton,
  ListItemIcon,
  ListItemText,
  Menu,
  MenuItem,
  Skeleton,
  Stack,
  Tab,
  Tabs,
  ToggleButton,
  ToggleButtonGroup,
  Typography,
} from "@mui/material";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useSearchParams } from "react-router-dom";
import type { TransportAdListModel } from "../../api/types";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { isDepartureWithin24Hours } from "../../components/ads/CancelMatchDialog";
import CloneRideDialog, { type CloneRideTarget } from "../../components/ads/CloneRideDialog";
import DeleteListingDialog from "../../components/ads/DeleteListingDialog";
import InstantBookBadge from "../../components/ads/InstantBookBadge";

type StatusTab = "active" | "past";
type TypeFilter = "all" | "needs" | "offers";

const PAGE_SIZE = 50;

function isAdExpired(startAt?: string): boolean {
  if (!startAt) return false;
  const ts = new Date(startAt).getTime();
  return !Number.isNaN(ts) && ts <= Date.now();
}

function getListAdActiveMatchCount(ad: TransportAdListModel): number {
  const bookedSeatFallback =
    !ad.isTransportNeed &&
    typeof ad.remainingSeatCount === "number" &&
    ad.remainingSeatCount < (ad.personSeatCount ?? 0)
      ? 1
      : 0;
  return Math.max(ad.activeMatchCount ?? 0, ad.pendingRequestCount ?? 0, bookedSeatFallback);
}

function getAdDetailPath(ad: TransportAdListModel, edit = false): string {
  const base = ad.isTransportNeed ? `/transportneeds/${ad.id}` : `/transportoffers/${ad.id}`;
  return edit ? `${base}?edit=1` : base;
}

function mergeUniqueAds(
  existing: TransportAdListModel[],
  incoming: TransportAdListModel[]
): TransportAdListModel[] {
  if (incoming.length === 0) return existing;
  const seen = new Set(existing.map((item) => item.id));
  const merged = [...existing];
  for (const item of incoming) {
    if (!item.id || !seen.has(item.id)) {
      if (item.id) seen.add(item.id);
      merged.push(item);
    }
  }
  return merged;
}

const MyAds = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();

  const statusTab: StatusTab = searchParams.get("status") === "past" ? "past" : "active";
  const typeParam = searchParams.get("type");
  const typeFilter: TypeFilter =
    typeParam === "needs" || typeParam === "offers" ? typeParam : "all";

  const [needs, setNeeds] = useState<TransportAdListModel[]>([]);
  const [offers, setOffers] = useState<TransportAdListModel[]>([]);
  const [needsPage, setNeedsPage] = useState(1);
  const [needsTotalPages, setNeedsTotalPages] = useState(1);
  const [needsTotalCount, setNeedsTotalCount] = useState(0);
  const [offersPage, setOffersPage] = useState(1);
  const [offersTotalPages, setOffersTotalPages] = useState(1);
  const [offersTotalCount, setOffersTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadingMore, setLoadingMore] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [loadMoreError, setLoadMoreError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);
  const [deleteSeriesTarget, setDeleteSeriesTarget] = useState<{
    scheduleId: string;
    scheduleName: string;
    isTransportNeed: boolean;
    affectedMatchCount: number;
    hasLateActiveMatch: boolean;
  } | null>(null);
  const [deletingSeries, setDeletingSeries] = useState(false);
  const [deleteSeriesSuccess, setDeleteSeriesSuccess] = useState(false);
  const [deleteSeriesError, setDeleteSeriesError] = useState<string | null>(null);
  const [cardMenuState, setCardMenuState] = useState<{
    anchorEl: HTMLElement;
    ad: TransportAdListModel;
  } | null>(null);
  const [cloneTarget, setCloneTarget] = useState<CloneRideTarget | null>(null);
  const loadMoreControllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef<string | null>(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = useMemo(() => getUserIdFromToken(auth.token), [auth.token]);

  const openCloneTarget = (ad: TransportAdListModel, reverseRoute: boolean) => {
    if (!ad.id) return;
    setCloneTarget({
      adId: ad.id,
      adType: ad.isTransportNeed ? "Need" : "Offer",
      originCity: ad.startLocationCity,
      destinationCity: ad.destinationLocationCity,
      reverseRoute,
      hasStops: !ad.isTransportNeed && (ad.stopLocations?.length ?? 0) > 0,
    });
  };

  useEffect(() => {
    loadMoreControllerRef.current?.abort();
    setLoadingMore(false);
    setLoadMoreError(null);

    const token = tokenRef.current;
    if (!hasToken || !token) {
      setLoading(false);
      return;
    }

    const controller = new AbortController();
    const load = async () => {
      setLoading(true);
      setLoadError(null);
      setNeedsPage(1);
      setNeedsTotalPages(1);
      setNeedsTotalCount(0);
      setOffersPage(1);
      setOffersTotalPages(1);
      setOffersTotalCount(0);

      const query = `page=1&pageSize=${PAGE_SIZE}&status=${statusTab}`;
      const [needsRes, offersRes] = await Promise.all([
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportNeeds}/mine?${query}`,
          token,
          controller.signal
        ),
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportOffers}/mine?${query}`,
          token,
          controller.signal
        ),
      ]);

      if (controller.signal.aborted || needsRes.aborted || offersRes.aborted) {
        return;
      }

      if (!needsRes.ok || !offersRes.ok) {
        const failed = !needsRes.ok ? needsRes : offersRes;
        setNeeds([]);
        setOffers([]);
        setLoadError(
          failed.messages?.filter(Boolean).join(" ") ||
            (!offersRes.ok ? offersRes.messages?.filter(Boolean).join(" ") : "") ||
            ""
        );
      } else {
        setNeeds(needsRes.data?.items ?? []);
        setNeedsPage(needsRes.data?.page ?? 1);
        setNeedsTotalPages(needsRes.data?.totalPages ?? 1);
        setNeedsTotalCount(needsRes.data?.totalCount ?? 0);
        setOffers(offersRes.data?.items ?? []);
        setOffersPage(offersRes.data?.page ?? 1);
        setOffersTotalPages(offersRes.data?.totalPages ?? 1);
        setOffersTotalCount(offersRes.data?.totalCount ?? 0);
      }

      setLoading(false);
    };

    void load();
    return () => {
      controller.abort();
      loadMoreControllerRef.current?.abort();
    };
  }, [hasToken, currentUserId, statusTab, reloadTick, connectivityRetryTick]);

  const visibleAds = useMemo(() => {
    const combined =
      typeFilter === "needs" ? needs : typeFilter === "offers" ? offers : [...needs, ...offers];

    return [...combined].sort((a, b) => {
      const aDate = statusTab === "past" ? a.startAt : a.createdAt;
      const bDate = statusTab === "past" ? b.startAt : b.createdAt;
      const aTime = aDate ? new Date(aDate).getTime() : 0;
      const bTime = bDate ? new Date(bDate).getTime() : 0;
      return bTime - aTime;
    });
  }, [needs, offers, typeFilter, statusTab]);

  const handleStatusChange = (_event: React.SyntheticEvent, nextStatus: StatusTab) => {
    setDeleteSeriesError(null);
    const next = new URLSearchParams(searchParams);
    if (nextStatus === "active") {
      next.delete("status");
    } else {
      next.set("status", nextStatus);
    }
    setSearchParams(next);
  };

  const getSeriesLabel = (ad: TransportAdListModel): string =>
    ad.scheduleName?.trim() || t("myAds.recurringSeries");

  const handleConfirmDeleteSeries = async (reason?: string) => {
    const token = tokenRef.current;
    if (!deleteSeriesTarget || !token) return;
    setDeletingSeries(true);
    setDeleteSeriesError(null);
    setDeleteSeriesSuccess(false);

    const baseEndpoint = deleteSeriesTarget.isTransportNeed ? CTransportNeeds : CTransportOffers;
    const seriesEndpoint = `${baseEndpoint}/schedule/${deleteSeriesTarget.scheduleId}`;
    const res = reason
      ? await BaseService.deleteResource<void>(seriesEndpoint, token, undefined, { reason })
      : await BaseService.deleteResource<void>(seriesEndpoint, token);

    setDeletingSeries(false);
    setDeleteSeriesTarget(null);
    if (res.ok) {
      setDeleteSeriesSuccess(true);
      setReloadTick((n) => n + 1);
    } else {
      setDeleteSeriesError(
        res.messages?.filter(Boolean).join(" ") || t("myAds.deleteSeriesFailed")
      );
    }
  };

  const handleTypeChange = (_event: React.MouseEvent<HTMLElement>, nextType: TypeFilter | null) => {
    if (!nextType) return;
    const next = new URLSearchParams(searchParams);
    if (nextType === "all") {
      next.delete("type");
    } else {
      next.set("type", nextType);
    }
    setSearchParams(next);
  };

  const hasMore =
    typeFilter === "needs"
      ? needsPage < needsTotalPages
      : typeFilter === "offers"
        ? offersPage < offersTotalPages
        : needsPage < needsTotalPages || offersPage < offersTotalPages;

  const totalVisibleCount =
    typeFilter === "needs"
      ? needsTotalCount
      : typeFilter === "offers"
        ? offersTotalCount
        : needsTotalCount + offersTotalCount;

  const handleLoadMore = async () => {
    const token = tokenRef.current;
    if (!token || loadingMore || !hasMore) return;
    const fetchNeeds = typeFilter !== "offers" && needsPage < needsTotalPages;
    const fetchOffers = typeFilter !== "needs" && offersPage < offersTotalPages;
    if (!fetchNeeds && !fetchOffers) return;

    loadMoreControllerRef.current?.abort();
    const controller = new AbortController();
    loadMoreControllerRef.current = controller;

    setLoadingMore(true);
    setLoadMoreError(null);

    const nextNeedsPage = needsPage + 1;
    const nextOffersPage = offersPage + 1;

    const [needsRes, offersRes] = await Promise.all([
      fetchNeeds
        ? BaseService.getPaged<TransportAdListModel>(
            `${CTransportNeeds}/mine?page=${nextNeedsPage}&pageSize=${PAGE_SIZE}&status=${statusTab}`,
            token,
            controller.signal
          )
        : Promise.resolve(null),
      fetchOffers
        ? BaseService.getPaged<TransportAdListModel>(
            `${CTransportOffers}/mine?page=${nextOffersPage}&pageSize=${PAGE_SIZE}&status=${statusTab}`,
            token,
            controller.signal
          )
        : Promise.resolve(null),
    ]);

    if (controller.signal.aborted || needsRes?.aborted || offersRes?.aborted) {
      return;
    }

    if ((needsRes && !needsRes.ok) || (offersRes && !offersRes.ok)) {
      const failed = needsRes && !needsRes.ok ? needsRes : offersRes;
      setLoadMoreError(failed?.messages?.filter(Boolean).join(" ") || t("myAds.loadMoreFailed"));
      setLoadingMore(false);
      return;
    }

    if (needsRes?.ok && needsRes.data) {
      setNeeds((prev) => mergeUniqueAds(prev, needsRes.data!.items ?? []));
      setNeedsPage(needsRes.data.page ?? nextNeedsPage);
      setNeedsTotalPages(needsRes.data.totalPages ?? needsTotalPages);
      setNeedsTotalCount(needsRes.data.totalCount ?? needsTotalCount);
    }
    if (offersRes?.ok && offersRes.data) {
      setOffers((prev) => mergeUniqueAds(prev, offersRes.data!.items ?? []));
      setOffersPage(offersRes.data.page ?? nextOffersPage);
      setOffersTotalPages(offersRes.data.totalPages ?? offersTotalPages);
      setOffersTotalCount(offersRes.data.totalCount ?? offersTotalCount);
    }

    setLoadingMore(false);
  };

  return (
    <Container maxWidth="lg" sx={{ my: 4 }}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={2}
        sx={{ mb: 3 }}
      >
        <Typography variant="h4" component="h1">
          {t("myAds.title")}
        </Typography>
        <Stack direction="row" spacing={1.5} flexWrap="wrap">
          <Button
            component={RouterLink}
            to="/transportneeds/create"
            variant="outlined"
            size="small"
            startIcon={<AddIcon />}
          >
            {t("myAds.addNeed")}
          </Button>
          <Button
            component={RouterLink}
            to="/transportoffers/create"
            variant="contained"
            size="small"
            startIcon={<AddIcon />}
          >
            {t("myAds.addOffer")}
          </Button>
        </Stack>
      </Stack>

      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "stretch", sm: "center" }}
        spacing={2}
        sx={{ mb: 3, borderBottom: 1, borderColor: "divider", pb: 1 }}
      >
        <Tabs
          value={statusTab}
          onChange={handleStatusChange}
          aria-label={t("myAds.statusTabsLabel")}
        >
          <Tab value="active" label={t("myAds.tabActive")} />
          <Tab value="past" label={t("myAds.tabPast")} />
        </Tabs>

        <ToggleButtonGroup
          value={typeFilter}
          exclusive
          onChange={handleTypeChange}
          size="small"
          aria-label={t("myAds.typeFilterLabel")}
        >
          <ToggleButton value="all">{t("myAds.filterAll")}</ToggleButton>
          <ToggleButton value="needs">{t("myAds.filterNeeds")}</ToggleButton>
          <ToggleButton value="offers">{t("myAds.filterOffers")}</ToggleButton>
        </ToggleButtonGroup>
      </Stack>

      {deleteSeriesSuccess ? (
        <Alert severity="success" onClose={() => setDeleteSeriesSuccess(false)} sx={{ mb: 2 }}>
          {t("myAds.deleteSeriesSuccess")}
        </Alert>
      ) : null}
      {deleteSeriesError ? (
        <Alert severity="error" onClose={() => setDeleteSeriesError(null)} sx={{ mb: 2 }}>
          {deleteSeriesError}
        </Alert>
      ) : null}

      {loading ? (
        <Grid container spacing={2}>
          {[0, 1, 2].map((i) => (
            <Grid item xs={12} md={6} key={i}>
              <Skeleton variant="rounded" height={170} />
            </Grid>
          ))}
        </Grid>
      ) : loadError !== null ? (
        serverUnreachable ? null : (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("myAds.loadFailed")}
          </Alert>
        )
      ) : visibleAds.length === 0 ? (
        <Card variant="outlined">
          <CardContent>
            <Typography variant="body1" color="text.secondary" gutterBottom>
              {statusTab === "past" ? t("myAds.emptyPast") : t("myAds.emptyActive")}
            </Typography>
            <Stack direction="row" spacing={2} sx={{ mt: 2 }}>
              <Button
                component={RouterLink}
                to="/transportneeds/create"
                variant="outlined"
                size="small"
              >
                {t("myAds.addNeed")}
              </Button>
              <Button
                component={RouterLink}
                to="/transportoffers/create"
                variant="contained"
                size="small"
              >
                {t("myAds.addOffer")}
              </Button>
            </Stack>
          </CardContent>
        </Card>
      ) : (
        <Grid container spacing={2}>
          {visibleAds.map((ad) => {
            const expired = statusTab === "past" || isAdExpired(ad.startAt);
            const hasRemaining = !ad.isTransportNeed && typeof ad.remainingSeatCount === "number";
            const isFull = hasRemaining && (ad.remainingSeatCount ?? 0) <= 0;
            return (
              <Grid item xs={12} md={6} key={`${ad.isTransportNeed ? "need" : "offer"}-${ad.id}`}>
                <Card
                  variant="outlined"
                  sx={{
                    height: "100%",
                    display: "flex",
                    flexDirection: "column",
                    justifyContent: "space-between",
                    opacity: expired ? 0.92 : 1,
                  }}
                >
                  <CardContent>
                    <Stack
                      direction="row"
                      justifyContent="space-between"
                      alignItems="center"
                      spacing={1}
                      sx={{ mb: 1.5 }}
                    >
                      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap">
                        <Chip
                          size="small"
                          icon={
                            ad.isTransportNeed ? (
                              <PersonIcon fontSize="small" />
                            ) : (
                              <DirectionsCarIcon fontSize="small" />
                            )
                          }
                          label={ad.isTransportNeed ? t("myAds.typeNeed") : t("myAds.typeOffer")}
                          color={ad.isTransportNeed ? "primary" : "info"}
                          variant="outlined"
                        />
                        {ad.scheduleId ? (
                          <Chip
                            size="small"
                            icon={<RepeatIcon fontSize="small" />}
                            label={getSeriesLabel(ad)}
                            color="secondary"
                            variant="outlined"
                          />
                        ) : null}
                        {!ad.isTransportNeed && ad.instantBookEnabled ? (
                          <InstantBookBadge size="small" />
                        ) : null}
                        {expired ? (
                          <Chip size="small" label={t("myAds.expired")} color="warning" />
                        ) : null}
                        {isFull ? (
                          <Chip size="small" label={t("ads.card.full")} color="error" />
                        ) : null}
                        {(ad.pendingRequestCount ?? 0) > 0 ? (
                          <Chip
                            size="small"
                            color="warning"
                            component={RouterLink}
                            to={getAdDetailPath(ad, false)}
                            clickable
                            label={t("myAds.pendingRequestsBadge", {
                              count: ad.pendingRequestCount,
                            })}
                          />
                        ) : null}
                        {(ad.unreadMessageCount ?? 0) > 0 ? (
                          <Chip
                            size="small"
                            color="error"
                            variant="outlined"
                            icon={<ChatIcon fontSize="small" />}
                            component={RouterLink}
                            to={getAdDetailPath(ad, false)}
                            clickable
                            label={t("myAds.unreadMessagesBadge", {
                              count: ad.unreadMessageCount,
                            })}
                          />
                        ) : null}
                      </Stack>
                      <Typography
                        variant="h6"
                        component="span"
                        color="primary.main"
                        fontWeight={700}
                      >
                        {ad.price} €
                      </Typography>
                    </Stack>

                    <Typography variant="h6" component="h2" gutterBottom>
                      {ad.startLocationCity} &rarr; {ad.destinationLocationCity}
                    </Typography>

                    <Stack direction="row" spacing={2} alignItems="center" flexWrap="wrap">
                      <Box sx={{ display: "inline-flex", alignItems: "center", gap: 0.5 }}>
                        <CalendarMonthIcon fontSize="small" color="action" />
                        <Typography variant="body2" color="text.secondary">
                          {ad.startAt ? ToTextHelper.dateToText(ad.startAt, lang) : "-"}
                        </Typography>
                      </Box>
                      <Typography variant="body2" color="text.secondary">
                        {hasRemaining
                          ? t("ads.card.seatsRemaining", {
                              remaining: ad.remainingSeatCount,
                              total: ad.personSeatCount ?? 0,
                            })
                          : `${ad.personSeatCount ?? 0} ${t("common.seat", { count: ad.personSeatCount ?? 0 })}`}
                      </Typography>
                    </Stack>
                  </CardContent>

                  <CardActions
                    sx={{
                      px: 2,
                      pb: 2,
                      pt: 0,
                      justifyContent: "flex-end",
                      gap: 1,
                      flexWrap: "wrap",
                    }}
                  >
                    <Button
                      component={RouterLink}
                      to={getAdDetailPath(ad, false)}
                      size="small"
                      variant="outlined"
                    >
                      {t("common.view")}
                    </Button>
                    {expired ? (
                      <>
                        <Button
                          size="small"
                          variant="contained"
                          color="primary"
                          startIcon={<ReplayIcon fontSize="small" />}
                          onClick={() => openCloneTarget(ad, false)}
                        >
                          {t("repeatRide.rideAgain")}
                        </Button>
                        <Button
                          size="small"
                          variant="outlined"
                          color="primary"
                          startIcon={<SwapHorizIcon fontSize="small" />}
                          onClick={() => openCloneTarget(ad, true)}
                        >
                          {t("repeatRide.postReturnTrip")}
                        </Button>
                      </>
                    ) : (
                      <>
                        <Button
                          component={RouterLink}
                          to={getAdDetailPath(ad, true)}
                          size="small"
                          variant="text"
                          color="primary"
                          startIcon={<EditCalendarIcon fontSize="small" />}
                        >
                          {t("common.edit")}
                        </Button>
                        <IconButton
                          size="small"
                          aria-label={t("myAds.moreActions")}
                          onClick={(event) =>
                            setCardMenuState({ anchorEl: event.currentTarget, ad })
                          }
                        >
                          <MoreVertIcon fontSize="small" />
                        </IconButton>
                      </>
                    )}
                  </CardActions>
                </Card>
              </Grid>
            );
          })}
        </Grid>
      )}

      {!loading && loadError === null && visibleAds.length > 0 ? (
        <>
          {loadMoreError ? (
            <Alert severity="error" sx={{ mt: 2 }}>
              {loadMoreError}
            </Alert>
          ) : null}
          {hasMore || totalVisibleCount > visibleAds.length || visibleAds.length > PAGE_SIZE ? (
            <Stack alignItems="center" spacing={1.5} sx={{ mt: 3 }}>
              <Typography variant="body2" color="text.secondary">
                {t("common.showingOf", {
                  shown: visibleAds.length,
                  total: Math.max(totalVisibleCount, visibleAds.length),
                })}
              </Typography>
              {hasMore ? (
                <Button
                  variant="outlined"
                  onClick={() => void handleLoadMore()}
                  disabled={loadingMore}
                  startIcon={loadingMore ? <CircularProgress size={16} color="inherit" /> : null}
                >
                  {t("common.loadMore")}
                </Button>
              ) : null}
            </Stack>
          ) : null}
        </>
      ) : null}

      <DeleteListingDialog
        open={Boolean(deleteSeriesTarget)}
        busy={deletingSeries}
        titleId="delete-series-dialog-title"
        title={t("myAds.deleteSeriesDialogTitle")}
        description={t("myAds.deleteSeriesDialogDescription", {
          name: deleteSeriesTarget?.scheduleName ?? "",
        })}
        affectedMatchCount={deleteSeriesTarget?.affectedMatchCount ?? 0}
        affectedMatchesWarning={
          (deleteSeriesTarget?.affectedMatchCount ?? 0) > 0
            ? t("myAds.deleteSeriesAffectedMatchesWarning", {
                count: deleteSeriesTarget?.affectedMatchCount ?? 0,
              })
            : undefined
        }
        showLateCancelWarning={Boolean(deleteSeriesTarget?.hasLateActiveMatch)}
        lateCancelWarningBody={t("myAds.lateDeleteSeriesWarningBody")}
        reasonPlaceholder={t("myAds.deleteSeriesReasonPlaceholder")}
        onClose={() => setDeleteSeriesTarget(null)}
        onConfirm={handleConfirmDeleteSeries}
      />

      <Menu
        anchorEl={cardMenuState?.anchorEl ?? null}
        open={Boolean(cardMenuState)}
        onClose={() => setCardMenuState(null)}
      >
        {cardMenuState?.ad ? (
          <MenuItem
            onClick={() => {
              const targetAd = cardMenuState.ad;
              setCardMenuState(null);
              openCloneTarget(targetAd, false);
            }}
          >
            <ListItemIcon>
              <ReplayIcon fontSize="small" />
            </ListItemIcon>
            <ListItemText>{t("repeatRide.rideAgain")}</ListItemText>
          </MenuItem>
        ) : null}
        {cardMenuState?.ad ? (
          <MenuItem
            onClick={() => {
              const targetAd = cardMenuState.ad;
              setCardMenuState(null);
              openCloneTarget(targetAd, true);
            }}
          >
            <ListItemIcon>
              <SwapHorizIcon fontSize="small" />
            </ListItemIcon>
            <ListItemText>{t("repeatRide.postReturnTrip")}</ListItemText>
          </MenuItem>
        ) : null}
        {cardMenuState?.ad.scheduleId ? (
          <MenuItem
            onClick={() => {
              const targetAd = cardMenuState.ad;
              const isNeedSeries = Boolean(targetAd.isTransportNeed);
              const seriesOccurrences = (isNeedSeries ? needs : offers).filter(
                (item) => item.scheduleId === targetAd.scheduleId && !isAdExpired(item.startAt)
              );
              const affectedMatchCount = seriesOccurrences.reduce(
                (sum, item) => sum + getListAdActiveMatchCount(item),
                0
              );
              const hasLateActiveMatch = seriesOccurrences.some(
                (item) =>
                  getListAdActiveMatchCount(item) > 0 && isDepartureWithin24Hours(item.startAt)
              );
              setCardMenuState(null);
              setDeleteSeriesError(null);
              setDeleteSeriesSuccess(false);
              setDeleteSeriesTarget({
                scheduleId: targetAd.scheduleId!,
                scheduleName: getSeriesLabel(targetAd),
                isTransportNeed: isNeedSeries,
                affectedMatchCount,
                hasLateActiveMatch,
              });
            }}
          >
            <ListItemIcon>
              <DeleteSweepIcon fontSize="small" color="error" />
            </ListItemIcon>
            <ListItemText sx={{ color: "error.main" }}>{t("myAds.deleteSeries")}</ListItemText>
          </MenuItem>
        ) : null}
      </Menu>
      <CloneRideDialog target={cloneTarget} jwt={auth.token} onClose={() => setCloneTarget(null)} />
    </Container>
  );
};

export default MyAds;
