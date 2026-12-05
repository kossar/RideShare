import { useContext, useEffect, useState } from "react";
import { Box, Container, Grid, Skeleton, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { AppContext } from "../../context/AppContext";
import Welcome from "../../components/home/Welcome";
import CardContainer from "../../components/card/CardContainer";
import UpcomingRidesSidebar from "../../components/schedule/UpcomingRidesSidebar";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { BaseService } from "../../services/BaseService";
import { CTransportAds } from "../../configuration";

const HomeIndex = () => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [items, setItems] = useState<ITransportAdListItem[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let active = true;
    const loadData = async () => {
      setLoading(true);
      const result = await BaseService.getAll<ITransportAdListItem>(
        `${CTransportAds}${10}`,
        auth.token
      );
      if (active) {
        if (result.ok && result.data) {
          setItems(result.data);
        }
        setLoading(false);
      }
    };

    void loadData();
    return () => {
      active = false;
    };
  }, [auth.token]);

  return (
    <>
      {auth.token === null ? <Welcome /> : null}
      <Container maxWidth={auth.token ? "lg" : "md"} component="div" sx={{ my: 3 }}>
        <Grid container spacing={3}>
          <Grid item xs={12} lg={auth.token ? 8 : 12}>
            <Typography variant="h4" component={auth.token ? "h1" : "h2"} mt={1}>
              {t("home.latestAds")}
            </Typography>
            {loading ? (
              <Box sx={{ mt: 2, display: "flex", flexDirection: "column", gap: 2 }}>
                <Skeleton variant="rounded" height={120} />
                <Skeleton variant="rounded" height={120} />
              </Box>
            ) : items.length === 0 ? (
              <Typography color="text.secondary" sx={{ mt: 3 }}>
                {t("home.noActiveAds")}
              </Typography>
            ) : (
              items.map((item) => <CardContainer key={item.id} transportAd={item} />)
            )}
          </Grid>
          {auth.token ? (
            <Grid item lg={4} sx={{ display: { xs: "none", lg: "block" }, mt: { lg: 6 } }}>
              <UpcomingRidesSidebar />
            </Grid>
          ) : null}
        </Grid>
      </Container>
    </>
  );
};

export default HomeIndex;
