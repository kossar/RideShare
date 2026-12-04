import { Card, CardHeader, CardContent, Grid, Button, Typography, Box } from "@mui/material";
import { blue, teal } from "@mui/material/colors";
import { useContext } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import { AppContext } from "../../context/AppContext";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import CardLogin from "./CardLogin";
import CardPriceText from "./CardPriceText";
import CardText from "./CardText";

export type ITransportAdCardProps = {
  transportAd: ITransportAdListItem;
};
const CardContainer = (props: ITransportAdCardProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const appState = useContext(AppContext);
  const color = props.transportAd.isTransportNeed ? teal[700] : blue[700];

  const unit = t("common.seat", { count: props.transportAd.personSeatCount });
  const adTitle = props.transportAd.isTransportNeed
    ? t("ads.card.needTitle", { count: props.transportAd.personSeatCount, unit })
    : t("ads.card.offerTitle", { count: props.transportAd.personSeatCount, unit });

  const createdAtText = t("ads.card.createdAt", {
    date: ToTextHelper.dateToText(props.transportAd.createdAt, lang),
  });

  return (
    <Card sx={{ my: 2, p: 0 }}>
      <CardHeader
        sx={{
          bgcolor: color,
          py: 1,
          px: 2,
          ".MuiCardHeader-subheader": { display: { xs: "none", md: "flex" } },
        }}
        component="div"
        title={adTitle}
        titleTypographyProps={{ color: "white", typography: "h6" }}
        color="white"
        subheader={createdAtText}
        subheaderTypographyProps={{ color: "white", typography: "body2" }}
      />

      <CardContent>
        <Grid container>
          <Grid item xs={12} md={6}>
            <CardText
              name={t("ads.card.startLocation")}
              content={props.transportAd.startLocationCity}
            />
            <CardText
              name={t("ads.card.destinationLocation")}
              content={props.transportAd.destinationLocationCity}
            />
            <CardText
              name={t("ads.card.startAt")}
              content={ToTextHelper.dateToText(props.transportAd.startAt, lang)}
            />
          </Grid>
          <Grid
            item
            xs={12}
            md={6}
            sx={{
              display: "flex",
              flexDirection: { xs: "row", md: "column" },
              justifyContent: { xs: "space-between" },
            }}
          >
            <Box
              sx={{
                display: "flex",
                flexDirection: { xs: "column" },
                justifyContent: { xs: "flex-start", md: "flex-end" },
              }}
            >
              <CardPriceText name={t("ads.card.price")} content={`${props.transportAd.price} €`} />
              <Typography
                variant="body2"
                component={"p"}
                mr={1}
                sx={{ display: { xs: "flex", md: "none" } }}
              >
                {createdAtText}
              </Typography>
            </Box>

            {appState.auth.token === null ? (
              <CardLogin name={t("ads.card.loginToView")} />
            ) : (
              <Box
                sx={{
                  display: { xs: "flex" },
                  flexDirection: { xs: "column", md: "row" },
                  alignItems: "center",
                  justifyContent: "flex-end",
                }}
              >
                <Button
                  title={t("common.view")}
                  variant="contained"
                  size="medium"
                  component={RouterLink}
                  to={
                    props.transportAd.isTransportNeed
                      ? `/transportneeds/${props.transportAd.id}`
                      : `/transportoffers/${props.transportAd.id}`
                  }
                  sx={{ px: 4 }}
                >
                  {t("common.view")}
                </Button>
              </Box>
            )}
          </Grid>
        </Grid>
      </CardContent>
    </Card>
  );
};

export default CardContainer;
