import { Container, Grid, Typography, Box, Button } from "@mui/material";
import { blue } from "@mui/material/colors";
import { Link as RouterLink } from "react-router-dom";
import { useTranslation } from "react-i18next";

export default function Welcome() {
  const { t } = useTranslation();

  return (
    <Container component="div" maxWidth="xl" sx={{ bgcolor: blue[500], py: 3, zIndex: 0 }}>
      <Container component="div" maxWidth="md">
        <Grid container spacing={2}>
          <Grid item xs={12}>
            <Typography variant="h2" component="p" color="white">
              {t("common.brand")}
            </Typography>
          </Grid>
          <Grid item xs={12}>
            <Typography variant="h5" gutterBottom component="p" color="white">
              {t("welcome.subtitle")}
            </Typography>
          </Grid>
          <Grid item xs={12} md={4}>
            <Typography variant="h6" gutterBottom component="p" color="white">
              {t("welcome.ctaPrompt")}
            </Typography>
          </Grid>
          <Grid item xs={12} md={8}>
            <Box sx={{ display: { xs: "flex" } }}>
              <Button
                title={t("nav.login")}
                variant="contained"
                size="medium"
                sx={{ border: 1 }}
                component={RouterLink}
                to="/identity/login"
              >
                {t("nav.login")}
              </Button>
              <Typography variant="h6" gutterBottom component="p" color="white" mx={2} my={"auto"}>
                {t("common.or")}
              </Typography>
              <Button
                title={t("nav.register")}
                variant="contained"
                size="medium"
                sx={{ border: 1 }}
                component={RouterLink}
                to="/identity/register"
              >
                {t("nav.register")}
              </Button>
            </Box>
          </Grid>
        </Grid>
      </Container>
    </Container>
  );
}
