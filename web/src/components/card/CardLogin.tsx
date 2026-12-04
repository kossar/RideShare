import { Box, Button, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import { NavLink } from "react-router-dom";

export default function CardLogin(props: { name: string }) {
  const { t } = useTranslation();

  return (
    <Box
      component={"div"}
      sx={{
        display: { xs: "flex" },
        flexDirection: { xs: "column", md: "row" },
        alignItems: "center",
        justifyContent: "flex-end",
      }}
    >
      <Typography variant="body2" component={"p"} mr={1}>
        {props.name}
      </Typography>
      <Button
        title={t("nav.login")}
        variant="contained"
        size="small"
        component={NavLink}
        to="/identity/login"
      >
        {t("nav.login")}
      </Button>
    </Box>
  );
}
