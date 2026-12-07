import { useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink } from "react-router-dom";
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
  TextField,
  Typography,
} from "@mui/material";
import Errors from "../../components/Errors";
import { AccountService } from "../../services/AccountService";
import { createForgotPasswordSchema, ForgotPasswordFormValues } from "../../validation/schemas";

const ForgotPassword = () => {
  const { t, i18n } = useTranslation();
  const [submitted, setSubmitted] = useState(false);
  const [errorMessages, setErrorMessages] = useState<string[]>([]);

  const schema = useMemo(() => createForgotPasswordSchema(t), [t]);

  const {
    register,
    handleSubmit,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<ForgotPasswordFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { email: "" },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof ForgotPasswordFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const onSubmit = async (values: ForgotPasswordFormValues) => {
    setErrorMessages([]);
    const response = await AccountService.forgotPassword({ email: values.email.trim() });

    if (response.ok) {
      setSubmitted(true);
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
        : [t("auth.forgotPasswordFailed")]
    );
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            {t("auth.forgotPasswordTitle")}
          </Typography>
          <Typography variant="body2" color="text.secondary" px={2} mb={2}>
            {t("auth.forgotPasswordDescription")}
          </Typography>
          {errorMessages.length > 0 && <Errors messages={errorMessages} />}
          {submitted ? (
            <Box px={2}>
              <Alert severity="success" sx={{ mb: 3 }}>
                {t("auth.forgotPasswordSuccess")}
              </Alert>
              <Button component={RouterLink} to="/identity/login" variant="contained" fullWidth>
                {t("auth.backToLogin")}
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
              <TextField
                required
                id="forgot-password-email"
                label={t("auth.email")}
                type="email"
                variant="standard"
                fullWidth
                error={Boolean(errors.email)}
                helperText={errors.email?.message}
                {...register("email")}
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
                {t("auth.forgotPasswordSubmit")}
              </Button>
              <Box>
                <Divider sx={{ my: 2 }} />
                <Button component={RouterLink} to="/identity/login" variant="text" size="medium">
                  {t("auth.backToLogin")}
                </Button>
              </Box>
            </Box>
          )}
        </CardContent>
      </Card>
    </Container>
  );
};

export default ForgotPassword;
