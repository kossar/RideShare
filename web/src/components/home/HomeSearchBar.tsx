import SearchIcon from "@mui/icons-material/Search";
import {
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
import { FormEvent, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";

const HomeSearchBar = () => {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [adMode, setAdMode] = useState<"offer" | "need">("offer");
  const [originCity, setOriginCity] = useState("");
  const [destinationCity, setDestinationCity] = useState("");
  const [fromDate, setFromDate] = useState("");

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    const params = new URLSearchParams();
    if (originCity.trim()) params.set("originCity", originCity.trim());
    if (destinationCity.trim()) params.set("destinationCity", destinationCity.trim());
    if (fromDate.trim()) params.set("fromDate", fromDate.trim());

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

          <Grid container spacing={1.5} alignItems="center">
            <Grid item xs={12} sm={4}>
              <TextField
                label={t("ads.filter.originCity")}
                size="small"
                fullWidth
                value={originCity}
                onChange={(e) => setOriginCity(e.target.value)}
              />
            </Grid>
            <Grid item xs={12} sm={4}>
              <TextField
                label={t("ads.filter.destinationCity")}
                size="small"
                fullWidth
                value={destinationCity}
                onChange={(e) => setDestinationCity(e.target.value)}
              />
            </Grid>
            <Grid item xs={12} sm={2.5}>
              <TextField
                label={t("home.searchDate")}
                type="date"
                size="small"
                fullWidth
                InputLabelProps={{ shrink: true }}
                value={fromDate}
                onChange={(e) => setFromDate(e.target.value)}
              />
            </Grid>
            <Grid item xs={12} sm={1.5}>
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
        </Box>
      </CardContent>
    </Card>
  );
};

export default HomeSearchBar;
