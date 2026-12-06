import { Alert, Button, Container } from "@mui/material";
import { useTranslation } from "react-i18next";

export interface ServerStatusBannerProps {
  visible: boolean;
  onRetry: () => void;
}

const ServerStatusBanner = ({ visible, onRetry }: ServerStatusBannerProps) => {
  const { t } = useTranslation();

  if (!visible) {
    return null;
  }

  return (
    <Container maxWidth="lg" sx={{ mt: 2 }}>
      <Alert
        severity="error"
        variant="filled"
        role="alert"
        action={
          <Button color="inherit" size="small" onClick={onRetry}>
            {t("common.retry")}
          </Button>
        }
      >
        {t("errors.serverUnreachable")}
      </Alert>
    </Container>
  );
};

export default ServerStatusBanner;
