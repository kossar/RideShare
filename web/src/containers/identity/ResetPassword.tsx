import { useEffect, useMemo, useRef, useState } from "react";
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
import { AccountService } from "../../services/AccountService";
import { createResetPasswordSchema, ResetPasswordFormValues } from "../../validation/schemas";

const ResetPassword = () => {
  const { t, i18n } = useTranslation();
  const [searchParams] = useSearchParams();
  const emailFromUrl = searchParams.get("email") ?? "";
  const tokenFromUrl = searchParams.get("token") ?? "";
  const hasTokenInUrl = tokenFromUrl.trim().length > 0;

  const [resetSucceeded, setResetSucceeded] = useState(false);
  const [errorMessages, setErrorMessages] = useState<string[]>([]);

  const schema = useMemo(() => createResetPasswordSchema(t), [t]);

  const {
    register,
    handleSubmit,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<ResetPasswordFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      email: emailFromUrl,
      token: tokenFromUrl,
      newPassword: "",
      confirmNewPassword: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof ResetPasswordFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const onSubmit = async (values: ResetPasswordFormValues) => {
    setErrorMessages([]);
    const response = await AccountService.resetPassword({
      email: values.email.trim(),
      token: values.token.trim(),
      newPassword: values.newPassword,
      confirmNewPassword: values.confirmNewPassword,
    });

    if (response.ok) {
      setResetSucceeded(true);
      return;
    }

    if (response.statusCode === 429) {
      setErrorMessages(
        response.messages && response.messages.length > 0
          ? response.messages
          : [t("auth.rateLimited")]
      );
      return;
    }

    setErrorMessages(
      response.messages && response.messages.length > 0
        ? response.messages
        : [t("auth.resetPasswordFailed")]
    );
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            {t("auth.resetPasswordTitle")}
          </Typography>
          <Typography variant="body2" color="text.secondary" px={2} mb={2}>
            {t("auth.resetPasswordDescription")}
          </Typography>
          {errorMessages.length > 0 && <Errors messages={errorMessages} />}
          {resetSucceeded ? (
            <Box px={2}>
              <Alert severity="success" sx={{ mb: 3 }}>
                {t("auth.resetPasswordSuccess")}
              </Alert>
              <Button component={RouterLink} to="/identity/login" variant="contained" fullWidth>
                {t("auth.loginButton")}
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
              {!hasTokenInUrl && (
                <Alert severity="info" sx={{ mb: 2 }}>
                  {t("auth.resetPasswordMissingLinkInfo")}
                </Alert>
              )}
              <TextField
                required
                id="reset-password-email"
                label={t("auth.email")}
                type="email"
                variant="standard"
                fullWidth
                error={Boolean(errors.email)}
                helperText={errors.email?.message}
                {...register("email")}
              />
              {hasTokenInUrl ? (
                <input type="hidden" {...register("token")} />
              ) : (
                <TextField
                  required
                  id="reset-password-token"
                  label={t("auth.resetPasswordToken")}
                  type="text"
                  variant="standard"
                  fullWidth
                  error={Boolean(errors.token)}
                  helperText={errors.token?.message}
                  {...register("token")}
                />
              )}
              <TextField
                required
                id="reset-password-new"
                label={t("auth.resetPasswordNewPassword")}
                type="password"
                autoComplete="new-password"
                variant="standard"
                fullWidth
                error={Boolean(errors.newPassword)}
                helperText={errors.newPassword?.message}
                {...register("newPassword")}
              />
              <TextField
                required
                id="reset-password-confirm"
                label={t("auth.resetPasswordConfirmPassword")}
                type="password"
                autoComplete="new-password"
                variant="standard"
                fullWidth
                error={Boolean(errors.confirmNewPassword)}
                helperText={errors.confirmNewPassword?.message}
                {...register("confirmNewPassword")}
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
                {t("auth.resetPasswordSubmit")}
              </Button>
              <Box>
                <Divider sx={{ my: 2 }} />
                <Stack direction="row" spacing={2} flexWrap="wrap">
                  <Button component={RouterLink} to="/identity/login" variant="text" size="medium">
                    {t("auth.backToLogin")}
                  </Button>
                  <Button
                    component={RouterLink}
                    to="/identity/forgot-password"
                    variant="text"
                    size="medium"
                  >
                    {t("auth.requestNewResetLink")}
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

export default ResetPassword;
