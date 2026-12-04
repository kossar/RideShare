import { Container, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";

const Page404 = () => {
  const { t } = useTranslation();
  return (
    <Container maxWidth="sm" sx={{ my: 6, textAlign: "center" }}>
      <Typography variant="h4" component="h1">
        {t("errors.pageNotFound")}
      </Typography>
    </Container>
  );
};

export default Page404;
