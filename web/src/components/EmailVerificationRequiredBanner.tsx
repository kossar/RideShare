import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Stack,
  type SxProps,
  type Theme,
} from "@mui/material";
import { useContext, useState } from "react";
import { useTranslation } from "react-i18next";
import { AppContext } from "../context/AppContext";
import { AccountService } from "../services/AccountService";

export interface EmailVerificationRequiredBannerProps {
  jwt?: string | null;
  sx?: SxProps<Theme>;
}

const EmailVerificationRequiredBanner = ({ jwt, sx }: EmailVerificationRequiredBannerProps) => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [resending, setResending] = useState(false);
  const [resent, setResent] = useState(false);
  const [resendError, setResendError] = useState<string | null>(null);

  const token = jwt ?? auth.token;

  const handleResend = async () => {
    if (!token || resending) {
      return;
    }
    setResending(true);
    setResent(false);
    setResendError(null);

    const res = await AccountService.resendConfirmationEmail(token);
    setResending(false);

    if (res.ok) {
      setResent(true);
      return;
    }

    if (res.statusCode === 429) {
      setResendError(res.messages?.filter(Boolean).join(" ") || t("auth.rateLimited"));
      return;
    }

    setResendError(
      res.messages?.filter(Boolean).join(" ") || t("profile.resendVerificationFailed")
    );
  };

  return (
    <Box sx={sx}>
      <Stack spacing={1}>
        <Alert
          severity="warning"
          sx={{
            "& .MuiAlert-message": {
              width: "100%",
            },
          }}
        >
          <Stack spacing={1} alignItems="flex-start">
            <Box>{t("auth.emailVerificationRequiredBanner")}</Box>
            {token ? (
              <Button
                color="inherit"
                variant="outlined"
                size="small"
                disabled={resending}
                startIcon={resending ? <CircularProgress size={14} color="inherit" /> : null}
                onClick={() => void handleResend()}
              >
                {t("profile.resendVerificationButton")}
              </Button>
            ) : null}
          </Stack>
        </Alert>
        {resent ? <Alert severity="success">{t("profile.resendVerificationSuccess")}</Alert> : null}
        {resendError ? <Alert severity="error">{resendError}</Alert> : null}
      </Stack>
    </Box>
  );
};

export default EmailVerificationRequiredBanner;
