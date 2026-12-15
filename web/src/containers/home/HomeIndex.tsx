import { useContext, useEffect, useState } from "react";
import {
  Alert,
  Box,
  Button,
  Container,
  Grid,
  Skeleton,
  Typography,
  useMediaQuery,
} from "@mui/material";
import { useTheme } from "@mui/material/styles";
import { useTranslation } from "react-i18next";
import { AppContext } from "../../context/AppContext";
import HomeSearchBar from "../../components/home/HomeSearchBar";
import Welcome from "../../components/home/Welcome";
import CardContainer from "../../components/card/CardContainer";
import FrequentRoutesStrip from "../../components/ads/FrequentRoutesStrip";
import MobileNextRideCard from "../../components/schedule/MobileNextRideCard";
import UpcomingRidesSidebar from "../../components/schedule/UpcomingRidesSidebar";
import type { TransportAdListModel } from "../../api/types";
import { BaseService } from "../../services/BaseService";
import { CTransportAds } from "../../configuration";

const HomeIndex = () => {
  const { t } = useTranslation();
  const theme = useTheme();
  const isDesktop = useMediaQuery(theme.breakpoints.up("lg"));
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);
  const [items, setItems] = useState<TransportAdListModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    const loadData = async () => {
      setLoading(true);
      setLoadError(null);
      const result = await BaseService.getAll<TransportAdListModel>(
        `${CTransportAds}${10}`,
        auth.token,
        controller.signal
      );
      if (controller.signal.aborted || result.aborted) {
        return;
      }
      if (result.ok && result.data) {
        setItems(result.data);
      } else {
        setLoadError(result.messages?.filter(Boolean).join(" ") || "");
      }
      setLoading(false);
    };

    void loadData();
    return () => {
      controller.abort();
    };
  }, [auth.token, reloadTick, connectivityRetryTick]);

  const showSidebar = Boolean(auth.token) && isDesktop;
  const showMobileNextRide = Boolean(auth.token) && !isDesktop;

  return (
    <>
      {auth.token === null ? <Welcome /> : null}
      <Container maxWidth={auth.token ? "lg" : "md"} component="div" sx={{ my: 3 }}>
        <HomeSearchBar />
        {auth.token ? <FrequentRoutesStrip /> : null}
        {showMobileNextRide ? <MobileNextRideCard /> : null}
        <Grid container spacing={3}>
          <Grid item xs={12} lg={showSidebar ? 8 : 12}>
            <Typography variant="h4" component={auth.token ? "h1" : "h2"} mt={1}>
              {t("home.latestAds")}
            </Typography>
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
                    <Button
                      color="inherit"
                      size="small"
                      onClick={() => setReloadTick((n) => n + 1)}
                    >
                      {t("common.retry")}
                    </Button>
                  }
                >
                  {loadError || t("errors.requestFailed")}
                </Alert>
              )
            ) : items.length === 0 ? (
              <Typography color="text.secondary" sx={{ mt: 3 }}>
                {t("home.noActiveAds")}
              </Typography>
            ) : (
              items.map((item) => <CardContainer key={item.id} transportAd={item} />)
            )}
          </Grid>
          {showSidebar ? (
            <Grid item lg={4} sx={{ mt: { lg: 6 } }}>
              <UpcomingRidesSidebar />
            </Grid>
          ) : null}
        </Grid>
      </Container>
    </>
  );
};

export default HomeIndex;
