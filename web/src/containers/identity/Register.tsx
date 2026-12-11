import {
  Box,
  Button,
  Card,
  CardContent,
  Checkbox,
  CircularProgress,
  Container,
  Divider,
  FormControlLabel,
  FormGroup,
  Link,
  TextField,
  Typography,
} from "@mui/material";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import { Trans, useTranslation } from "react-i18next";
import Errors from "../../components/Errors";
import { AppContext } from "../../context/AppContext";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { AccountService } from "../../services/AccountService";
import { createRegisterSchema, RegisterFormValues } from "../../validation/schemas";

const Register = () => {
  const { t, i18n } = useTranslation();
  const appState = useContext(AppContext);
  const [rememberMe, setRememberMe] = useState(true);
  const [displayBackEndErrors, setDisplayBackEndErrors] = useState(false);
  const [errorMessages, setErrorMessages] = useState(ValidationInitializer.initMessages());
  const navigate = useNavigate();

  const schema = useMemo(() => createRegisterSchema(t), [t]);

  const {
    register,
    handleSubmit,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<RegisterFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      firstName: "",
      lastName: "",
      phoneNumber: "",
      email: "",
      password: "",
      passwordConfirmation: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof RegisterFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const onSubmit = async (values: RegisterFormValues) => {
    setDisplayBackEndErrors(false);
    const result = await AccountService.register(values);
    if ("token" in result) {
      appState.setState(result, rememberMe);
      navigate("/");
    } else {
      setDisplayBackEndErrors(true);
      setErrorMessages({ messages: result.messages ?? [t("auth.registerFailed")] });
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            {t("auth.registerTitle")}
          </Typography>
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
              id="register-firstName"
              label={t("auth.firstName")}
              variant="standard"
              fullWidth
              error={Boolean(errors.firstName)}
              helperText={errors.firstName?.message}
              {...register("firstName")}
            />
            <TextField
              required
              id="register-LastName"
              label={t("auth.lastName")}
              variant="standard"
              fullWidth
              error={Boolean(errors.lastName)}
              helperText={errors.lastName?.message}
              {...register("lastName")}
            />
            <TextField
              required
              id="phone-number"
              label={t("auth.phone")}
              type="tel"
              variant="standard"
              fullWidth
              error={Boolean(errors.phoneNumber)}
              helperText={errors.phoneNumber?.message}
              {...register("phoneNumber")}
            />
            <TextField
              required
              id="register-email"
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
              id="register-password"
              label={t("auth.password")}
              type="password"
              autoComplete="new-password"
              variant="standard"
              fullWidth
              error={Boolean(errors.password)}
              helperText={errors.password?.message}
              {...register("password")}
            />
            <TextField
              required
              id="register-password-confirmation"
              label={t("auth.passwordConfirmation")}
              type="password"
              autoComplete="new-password"
              variant="standard"
              fullWidth
              error={Boolean(errors.passwordConfirmation)}
              helperText={errors.passwordConfirmation?.message}
              {...register("passwordConfirmation")}
            />
            <FormGroup>
              <FormControlLabel
                control={
                  <Checkbox
                    checked={rememberMe}
                    onChange={(e) => setRememberMe(e.target.checked)}
                  />
                }
                label={t("auth.rememberMe")}
              />
            </FormGroup>
            {displayBackEndErrors ? <Errors messages={errorMessages.messages} /> : null}
            <Typography variant="body2" color="text.secondary" sx={{ mt: 1.5 }}>
              <Trans
                i18nKey="auth.registerLegalAgreement"
                components={{
                  terms: <Link component={RouterLink} to="/terms" underline="hover" />,
                  privacy: <Link component={RouterLink} to="/privacy" underline="hover" />,
                }}
              />
            </Typography>
            <Button
              variant="contained"
              type="submit"
              size="large"
              sx={{ my: 2 }}
              fullWidth
              disabled={isSubmitting}
              startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
            >
              {t("auth.registerButton")}
            </Button>
            <Box>
              <Divider />
              <Typography variant="h6" gutterBottom component="p" my={2}>
                {t("auth.alreadyHaveAccount")}
              </Typography>
              <Button component={RouterLink} to="/identity/login" variant="contained" size="medium">
                {t("auth.loginButton")}
              </Button>
            </Box>
          </Box>
        </CardContent>
      </Card>
    </Container>
  );
};

export default Register;
