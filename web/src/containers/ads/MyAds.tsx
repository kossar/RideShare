import {
  Add as AddIcon,
  CalendarMonth as CalendarMonthIcon,
  DirectionsCar as DirectionsCarIcon,
  EditCalendar as EditCalendarIcon,
  Person as PersonIcon,
} from "@mui/icons-material";
import {
  Alert,
  Box,
  Button,
  Card,
  CardActions,
  CardContent,
  Chip,
  Container,
  Grid,
  Skeleton,
  Stack,
  Tab,
  Tabs,
  ToggleButton,
  ToggleButtonGroup,
  Typography,
} from "@mui/material";
import { useContext, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useSearchParams } from "react-router-dom";
import type { TransportAdListModel } from "../../api/types";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";

type StatusTab = "active" | "past";
type TypeFilter = "all" | "needs" | "offers";

const PAGE_SIZE = 50;

function isAdExpired(startAt?: string): boolean {
  if (!startAt) return false;
  const ts = new Date(startAt).getTime();
  return !Number.isNaN(ts) && ts <= Date.now();
}

function getAdDetailPath(ad: TransportAdListModel, edit = false): string {
  const base = ad.isTransportNeed ? `/transportneeds/${ad.id}` : `/transportoffers/${ad.id}`;
  return edit ? `${base}?edit=1` : base;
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
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    if (!auth.token) {
      setLoading(false);
      return;
    }

    const controller = new AbortController();
    const load = async () => {
      setLoading(true);
      setLoadError(null);

      const query = `page=1&pageSize=${PAGE_SIZE}&status=${statusTab}`;
      const [needsRes, offersRes] = await Promise.all([
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportNeeds}/mine?${query}`,
          auth.token,
          controller.signal
        ),
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportOffers}/mine?${query}`,
          auth.token,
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
        setOffers(offersRes.data?.items ?? []);
      }

      setLoading(false);
    };

    void load();
    return () => {
      controller.abort();
    };
  }, [auth.token, statusTab, reloadTick, connectivityRetryTick]);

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
    const next = new URLSearchParams(searchParams);
    if (nextStatus === "active") {
      next.delete("status");
    } else {
      next.set("status", nextStatus);
    }
    setSearchParams(next);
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
                        {expired ? (
                          <Chip size="small" label={t("myAds.expired")} color="warning" />
                        ) : null}
                        {isFull ? (
                          <Chip size="small" label={t("ads.card.full")} color="error" />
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

                  <CardActions sx={{ px: 2, pb: 2, pt: 0, justifyContent: "flex-end", gap: 1 }}>
                    <Button
                      component={RouterLink}
                      to={getAdDetailPath(ad, false)}
                      size="small"
                      variant="outlined"
                    >
                      {t("common.view")}
                    </Button>
                    <Button
                      component={RouterLink}
                      to={getAdDetailPath(ad, true)}
                      size="small"
                      variant={expired ? "contained" : "text"}
                      color={expired ? "warning" : "primary"}
                      startIcon={<EditCalendarIcon fontSize="small" />}
                    >
                      {expired ? t("myAds.reschedule") : t("common.edit")}
                    </Button>
                  </CardActions>
                </Card>
              </Grid>
            );
          })}
        </Grid>
      )}
    </Container>
  );
};

export default MyAds;
