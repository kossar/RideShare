import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink, useLocation, useNavigate } from "react-router-dom";
import { useTranslation } from "react-i18next";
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
import { AppContext } from "../../context/AppContext";
import { AccountService } from "../../services/AccountService";
import Errors from "../../components/Errors";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { createLoginSchema, LoginFormValues } from "../../validation/schemas";

interface LoginLocationState {
  from?: {
    pathname?: string;
    search?: string;
    hash?: string;
  };
}

function getSafeRedirectPath(state: unknown): string {
  const from = (state as LoginLocationState | null)?.from;
  const pathname = from?.pathname;
  if (
    typeof pathname !== "string" ||
    !pathname.startsWith("/") ||
    pathname.startsWith("//") ||
    pathname.includes("\\") ||
    pathname.startsWith("/identity/login") ||
    pathname.startsWith("/identity/register") ||
    pathname.startsWith("/identity/forgot-password") ||
    pathname.startsWith("/identity/reset-password")
  ) {
    return "/";
  }
  const search = typeof from?.search === "string" && from.search.startsWith("?") ? from.search : "";
  const hash = typeof from?.hash === "string" && from.hash.startsWith("#") ? from.hash : "";
  const candidate = `${pathname}${search}${hash}`;
  try {
    const resolved = new URL(candidate, window.location.origin);
    if (resolved.origin !== window.location.origin) {
      return "/";
    }
  } catch {
    return "/";
  }
  return candidate;
}

const Login = () => {
  const { t, i18n } = useTranslation();
  const appState = useContext(AppContext);
  const [rememberMe, setRememberMe] = useState(true);
  const [displayBackEndErrors, setDisplayBackEndErrors] = useState(false);
  const [errorMessages, setErrorMessages] = useState(ValidationInitializer.initMessages());
  const navigate = useNavigate();
  const location = useLocation();

  const schema = useMemo(() => createLoginSchema(t), [t]);

  const {
    register,
    handleSubmit,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { email: "", password: "" },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof LoginFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const onSubmit = async (values: LoginFormValues) => {
    setDisplayBackEndErrors(false);
    const result = await AccountService.login(values);

    if ("token" in result) {
      appState.setState(result, rememberMe);
      navigate(getSafeRedirectPath(location.state), { replace: true });
    } else {
      setDisplayBackEndErrors(true);
      setErrorMessages({ messages: result.messages ?? [t("auth.loginFailed")] });
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            {t("auth.loginTitle")}
          </Typography>
          {displayBackEndErrors && <Errors messages={errorMessages.messages} />}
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
              id="login-email"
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
              id="login-password"
              label={t("auth.password")}
              type="password"
              autoComplete="current-password"
              variant="standard"
              fullWidth
              error={Boolean(errors.password)}
              helperText={errors.password?.message}
              {...register("password")}
            />
            <Box
              sx={{
                display: "flex",
                alignItems: "center",
                justifyContent: "space-between",
                flexWrap: "wrap",
                gap: 1,
                mt: 1,
              }}
            >
              <FormGroup>
                <FormControlLabel
                  control={
                    <Checkbox
                      id="stay-loggedIn"
                      checked={rememberMe}
                      onChange={(e) => setRememberMe(e.target.checked)}
                    />
                  }
                  label={t("auth.rememberMe")}
                />
              </FormGroup>
              <Link
                component={RouterLink}
                to="/identity/forgot-password"
                variant="body2"
                underline="hover"
              >
                {t("auth.forgotPasswordLink")}
              </Link>
            </Box>
            <Button
              type="submit"
              variant="contained"
              size="large"
              sx={{ my: 2 }}
              fullWidth
              disabled={isSubmitting}
              startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
            >
              {t("auth.loginButton")}
            </Button>
            <Box>
              <Divider />
              <Typography variant="h6" gutterBottom component="p" my={2}>
                {t("auth.noAccountYet")}
              </Typography>
              <Button
                component={RouterLink}
                to="/identity/register"
                variant="contained"
                size="medium"
              >
                {t("auth.registerButton")}
              </Button>
            </Box>
          </Box>
        </CardContent>
      </Card>
    </Container>
  );
};

export default Login;
