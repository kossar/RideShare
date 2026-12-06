import { Box, Button, Container, Stack, Typography } from "@mui/material";
import { alpha, darken, useTheme } from "@mui/material/styles";
import { Link as RouterLink } from "react-router-dom";
import { useTranslation } from "react-i18next";

export default function Welcome() {
  const { t } = useTranslation();
  const theme = useTheme();
  const isDark = theme.palette.mode === "dark";
  const heroText = theme.palette.common.white;

  return (
    <Box
      component="section"
      sx={{
        background: isDark
          ? `linear-gradient(135deg, ${theme.palette.background.paper} 0%, ${darken(theme.palette.primary.dark, 0.55)} 55%, ${darken(theme.palette.info.dark, 0.45)} 100%)`
          : `linear-gradient(135deg, ${theme.palette.primary.main} 0%, ${theme.palette.primary.dark} 55%, ${theme.palette.info.main} 100%)`,
        color: heroText,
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
              color: heroText,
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
              color: alpha(heroText, 0.92),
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
            <Typography variant="body1" sx={{ color: alpha(heroText, 0.88) }}>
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
                  bgcolor: heroText,
                  color: theme.palette.grey[900],
                  "&:hover": {
                    bgcolor: theme.palette.grey[100],
                  },
                }}
              >
                {t("nav.login")}
              </Button>
              <Typography variant="body2" sx={{ color: heroText }}>
                {t("common.or")}
              </Typography>
              <Button
                title={t("nav.register")}
                variant="outlined"
                size="large"
                component={RouterLink}
                to="/identity/register"
                sx={{
                  color: heroText,
                  borderColor: alpha(heroText, 0.7),
                  "&:hover": {
                    borderColor: heroText,
                    bgcolor: alpha(heroText, 0.12),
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
