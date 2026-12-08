import { Box, Container, Link, Stack, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";

export default function Footer() {
  const { t } = useTranslation();

  return (
    <Box
      component="footer"
      sx={{
        mt: "auto",
        bgcolor: "background.paper",
        borderTop: 1,
        borderColor: "divider",
        py: 2.5,
      }}
    >
      <Container maxWidth="lg">
        <Stack
          direction={{ xs: "column", sm: "row" }}
          justifyContent="space-between"
          alignItems="center"
          spacing={1.5}
        >
          <Typography variant="body2" color="text.secondary">
            {t("common.brand")} &reg; {new Date().getFullYear()}
          </Typography>
          <Stack direction="row" spacing={2} alignItems="center">
            <Link
              component={RouterLink}
              to="/privacy"
              variant="body2"
              color="text.secondary"
              underline="hover"
            >
              {t("legal.privacyLink")}
            </Link>
            <Link
              component={RouterLink}
              to="/terms"
              variant="body2"
              color="text.secondary"
              underline="hover"
            >
              {t("legal.termsLink")}
            </Link>
          </Stack>
          <Typography variant="body2" color="text.secondary">
            rideshare@info.ee
          </Typography>
        </Stack>
      </Container>
    </Box>
  );
}
