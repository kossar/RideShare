import { Alert, Box, Button, CircularProgress, TextField, Typography } from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { AppContext } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import { ChangePasswordFormValues, createChangePasswordSchema } from "../../validation/schemas";
import Errors from "../Errors";

const ChangePasswordSection = () => {
  const { t, i18n } = useTranslation();
  const appState = useContext(AppContext);

  const [backendErrors, setBackendErrors] = useState<string[]>([]);
  const [changeSuccess, setChangeSuccess] = useState(false);

  const schema = useMemo(() => createChangePasswordSchema(t), [t]);

  const {
    register,
    handleSubmit,
    reset,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<ChangePasswordFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      currentPassword: "",
      newPassword: "",
      confirmNewPassword: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof ChangePasswordFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const onSubmit = async (values: ChangePasswordFormValues) => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }

    setBackendErrors([]);
    setChangeSuccess(false);

    const result = await AccountService.changePassword(
      {
        currentPassword: values.currentPassword,
        newPassword: values.newPassword,
        confirmNewPassword: values.confirmNewPassword,
      },
      token
    );

    if (result.ok && result.data?.token) {
      const nextRefreshToken = result.data.refreshToken ?? appState.auth.refreshToken;
      appState.setState({
        token: result.data.token,
        ...(nextRefreshToken ? { refreshToken: nextRefreshToken } : {}),
        firstname: result.data.firstname ?? appState.auth.firstname,
        lastname: result.data.lastname ?? appState.auth.lastname,
      });
      reset();
      setChangeSuccess(true);
    } else {
      setBackendErrors(
        result.messages && result.messages.length > 0
          ? result.messages
          : [t("profile.password.changeFailed")]
      );
    }
  };

  return (
    <Box
      component="form"
      noValidate
      onSubmit={handleSubmit(onSubmit)}
      sx={{ "& .MuiTextField-root": { my: 1 } }}
    >
      <Typography variant="h6" component="h2" gutterBottom>
        {t("profile.password.title")}
      </Typography>

      {changeSuccess ? (
        <Alert severity="success" sx={{ mb: 2 }}>
          {t("profile.password.changeSuccess")}
        </Alert>
      ) : null}

      <TextField
        required
        id="profile-currentPassword"
        label={t("profile.password.currentPassword")}
        type="password"
        autoComplete="current-password"
        variant="standard"
        fullWidth
        error={Boolean(errors.currentPassword)}
        helperText={errors.currentPassword?.message}
        {...register("currentPassword")}
      />
      <TextField
        required
        id="profile-newPassword"
        label={t("profile.password.newPassword")}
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
        id="profile-confirmNewPassword"
        label={t("profile.password.confirmNewPassword")}
        type="password"
        autoComplete="new-password"
        variant="standard"
        fullWidth
        error={Boolean(errors.confirmNewPassword)}
        helperText={errors.confirmNewPassword?.message}
        {...register("confirmNewPassword")}
      />

      {backendErrors.length > 0 ? <Errors messages={backendErrors} /> : null}

      <Button
        variant="outlined"
        type="submit"
        sx={{ mt: 2 }}
        disabled={isSubmitting}
        startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
      >
        {t("profile.password.submitButton")}
      </Button>
    </Box>
  );
};

export default ChangePasswordSection;
