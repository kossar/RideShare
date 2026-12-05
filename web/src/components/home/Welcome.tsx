import { Box, Button, Container, Stack, Typography } from "@mui/material";
import { useTheme } from "@mui/material/styles";
import { Link as RouterLink } from "react-router-dom";
import { useTranslation } from "react-i18next";

export default function Welcome() {
  const { t } = useTranslation();
  const theme = useTheme();
  const isDark = theme.palette.mode === "dark";

  return (
    <Box
      component="section"
      sx={{
        background: isDark
          ? "linear-gradient(135deg, #0F293A 0%, #0D4A48 55%, #1E293B 100%)"
          : "linear-gradient(135deg, #0F766E 0%, #0D6E8A 55%, #1D4ED8 100%)",
        color: "#FFFFFF",
        py: { xs: 5, md: 7 },
        borderBottom: 1,
        borderColor: "divider",
      }}
    >
      <Container maxWidth="md">
        <Stack spacing={2.5}>
          <Typography
            variant="h2"
            component="h1"
            sx={{
              color: "#FFFFFF",
              fontSize: { xs: "2.25rem", sm: "3rem" },
              lineHeight: 1.15,
            }}
          >
            {t("common.brand")}
          </Typography>
          <Typography
            variant="h5"
            component="p"
            sx={{
              color: "rgba(255, 255, 255, 0.92)",
              fontWeight: 500,
              maxWidth: 620,
              fontSize: { xs: "1.1rem", sm: "1.35rem" },
            }}
          >
            {t("welcome.subtitle")}
          </Typography>
          <Stack
            direction={{ xs: "column", sm: "row" }}
            spacing={2}
            alignItems={{ xs: "stretch", sm: "center" }}
            sx={{ pt: 1 }}
          >
            <Typography variant="body1" sx={{ color: "rgba(255, 255, 255, 0.88)" }}>
              {t("welcome.ctaPrompt")}
            </Typography>
            <Stack direction="row" spacing={1.5} alignItems="center">
              <Button
                title={t("nav.login")}
                variant="contained"
                size="large"
                component={RouterLink}
                to="/identity/login"
                sx={{
                  bgcolor: "#FFFFFF",
                  color: "#0F172A",
                  "&:hover": {
                    bgcolor: "#F1F5F9",
                  },
                }}
              >
                {t("nav.login")}
              </Button>
              <Typography variant="body2" sx={{ color: "#FFFFFF" }}>
                {t("common.or")}
              </Typography>
              <Button
                title={t("nav.register")}
                variant="outlined"
                size="large"
                component={RouterLink}
                to="/identity/register"
                sx={{
                  color: "#FFFFFF",
                  borderColor: "rgba(255, 255, 255, 0.7)",
                  "&:hover": {
                    borderColor: "#FFFFFF",
                    bgcolor: "rgba(255, 255, 255, 0.12)",
                  },
                }}
              >
                {t("nav.register")}
              </Button>
            </Stack>
          </Stack>
        </Stack>
      </Container>
    </Box>
  );
}
