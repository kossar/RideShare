import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink, useSearchParams } from "react-router-dom";
import { useTranslation } from "react-i18next";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CircularProgress,
  Container,
  Divider,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import Errors from "../../components/Errors";
import { AppContext } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import { ConfirmEmailFormValues, createConfirmEmailSchema } from "../../validation/schemas";

const ConfirmEmail = () => {
  const { t, i18n } = useTranslation();
  const appState = useContext(AppContext);
  const [searchParams] = useSearchParams();
  const emailFromUrl = searchParams.get("email") ?? "";
  const tokenFromUrl = searchParams.get("token") ?? "";
  const hasQueryLink = emailFromUrl.trim().length > 0 && tokenFromUrl.trim().length > 0;

  const [autoConfirming, setAutoConfirming] = useState(hasQueryLink);
  const [confirmed, setConfirmed] = useState(false);
  const [errorMessages, setErrorMessages] = useState<string[]>([]);

  const tRef = useRef(t);
  tRef.current = t;

  const schema = useMemo(() => createConfirmEmailSchema(t), [t]);

  const {
    register,
    handleSubmit,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<ConfirmEmailFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      email: emailFromUrl,
      token: tokenFromUrl,
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof ConfirmEmailFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const submitConfirmation = async (
    email: string,
    token: string,
    signal?: AbortSignal
  ): Promise<boolean> => {
    const response = await AccountService.confirmEmail(
      { email: email.trim(), token: token.trim() },
      signal
    );
    if (signal?.aborted || response.aborted) {
      return false;
    }

    if (response.ok) {
      setConfirmed(true);
      setErrorMessages([]);
      return true;
    }

    if (response.statusCode === 429) {
      setErrorMessages(
        response.messages && response.messages.length > 0
          ? response.messages
          : [tRef.current("auth.rateLimited")]
      );
      return false;
    }

    setErrorMessages(
      response.messages && response.messages.length > 0
        ? response.messages
        : [tRef.current("auth.confirmEmailFailed")]
    );
    return false;
  };

  useEffect(() => {
    if (!hasQueryLink) {
      setAutoConfirming(false);
      return;
    }

    const controller = new AbortController();
    setAutoConfirming(true);
    setConfirmed(false);
    setErrorMessages([]);

    void submitConfirmation(emailFromUrl, tokenFromUrl, controller.signal).finally(() => {
      if (!controller.signal.aborted) {
        setAutoConfirming(false);
      }
    });

    return () => {
      controller.abort();
    };
  }, [emailFromUrl, hasQueryLink, tokenFromUrl]);

  const onSubmit = async (values: ConfirmEmailFormValues) => {
    setErrorMessages([]);
    await submitConfirmation(values.email, values.token);
  };

  const isAuthenticated = Boolean(appState.auth.token);

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            {t("auth.confirmEmailTitle")}
          </Typography>
          <Typography variant="body2" color="text.secondary" px={2} mb={2}>
            {t("auth.confirmEmailDescription")}
          </Typography>

          {errorMessages.length > 0 && <Errors messages={errorMessages} />}

          {autoConfirming ? (
            <Stack direction="row" spacing={2} alignItems="center" px={2} py={3}>
              <CircularProgress size={24} />
              <Typography variant="body1">{t("auth.confirmEmailVerifying")}</Typography>
            </Stack>
          ) : confirmed ? (
            <Box px={2}>
              <Alert severity="success" sx={{ mb: 3 }}>
                {t("auth.confirmEmailSuccess")}
              </Alert>
              <Button
                component={RouterLink}
                to={isAuthenticated ? "/account/profile" : "/identity/login"}
                variant="contained"
                fullWidth
              >
                {isAuthenticated ? t("auth.goToProfile") : t("auth.loginButton")}
              </Button>
            </Box>
          ) : (
            <Box
              component="form"
              noValidate
              autoComplete="off"
              onSubmit={handleSubmit(onSubmit)}
              px={2}
              sx={{ "& .MuiTextField-root": { my: 1 } }}
            >
              {!hasQueryLink && (
                <Alert severity="info" sx={{ mb: 2 }}>
                  {t("auth.confirmEmailMissingLinkInfo")}
                </Alert>
              )}
              <TextField
                required
                id="confirm-email-address"
                label={t("auth.email")}
                type="email"
                variant="standard"
                fullWidth
                error={Boolean(errors.email)}
                helperText={errors.email?.message}
                {...register("email")}
              />
              <TextField
                required
                id="confirm-email-token"
                label={t("auth.confirmEmailToken")}
                type="text"
                variant="standard"
                fullWidth
                error={Boolean(errors.token)}
                helperText={errors.token?.message}
                {...register("token")}
              />
              <Button
                type="submit"
                variant="contained"
                size="large"
                sx={{ my: 2 }}
                fullWidth
                disabled={isSubmitting}
                startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
              >
                {t("auth.confirmEmailSubmit")}
              </Button>
              <Box>
                <Divider sx={{ my: 2 }} />
                <Stack direction="row" spacing={2} flexWrap="wrap">
                  {isAuthenticated ? (
                    <Button
                      component={RouterLink}
                      to="/account/profile"
                      variant="text"
                      size="medium"
                    >
                      {t("auth.goToProfile")}
                    </Button>
                  ) : null}
                  <Button component={RouterLink} to="/identity/login" variant="text" size="medium">
                    {t("auth.backToLogin")}
                  </Button>
                </Stack>
              </Box>
            </Box>
          )}
        </CardContent>
      </Card>
    </Container>
  );
};

export default ConfirmEmail;
