import { useContext, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink, useNavigate } from "react-router-dom";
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
  TextField,
  Typography,
} from "@mui/material";
import { AppContext } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import { IMessages } from "../../types/IMessages";
import { CLogin } from "../../configuration";
import Errors from "../../components/Errors";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { IAuth } from "../../types/IAuth";
import { saveAuthState } from "../../helpers/authStorage";
import { LoginFormValues, loginSchema } from "../../validation/schemas";

const Login = () => {
  const appState = useContext(AppContext);
  const [rememberMe, setRememberMe] = useState(true);
  const [displayBackEndErrors, setDisplayBackEndErrors] = useState(false);
  const [errorMessages, setErrorMessages] = useState(ValidationInitializer.initMessages());
  const navigate = useNavigate();

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<LoginFormValues>({
    resolver: zodResolver(loginSchema),
    defaultValues: { email: "", password: "" },
  });

  const onSubmit = async (values: LoginFormValues) => {
    setDisplayBackEndErrors(false);
    const result = await BaseService.post<IAuth | IMessages>(values, CLogin);

    if (result.ok && result.data) {
      const newState = result.data as IAuth;
      appState.setState(newState);
      saveAuthState(newState, rememberMe);
      navigate("/");
    } else {
      setDisplayBackEndErrors(true);
      setErrorMessages({ messages: result.messages ?? ["Sisselogimine ebaõnnestus."] });
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            Logi sisse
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
              label="E-mail"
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
              label="Parool"
              type="password"
              autoComplete="current-password"
              variant="standard"
              fullWidth
              error={Boolean(errors.password)}
              helperText={errors.password?.message}
              {...register("password")}
            />
            <FormGroup>
              <FormControlLabel
                control={
                  <Checkbox
                    id="stay-loggedIn"
                    checked={rememberMe}
                    onChange={(e) => setRememberMe(e.target.checked)}
                  />
                }
                label="Jäta mind meelde"
              />
            </FormGroup>
            <Button
              type="submit"
              variant="contained"
              size="large"
              sx={{ my: 2 }}
              fullWidth
              disabled={isSubmitting}
              startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
            >
              Logi sisse
            </Button>
            <Box>
              <Divider />
              <Typography variant="h6" gutterBottom component="p" my={2}>
                Kontot veel ei ole?
              </Typography>
              <Button
                component={RouterLink}
                to="/identity/register"
                variant="contained"
                size="medium"
              >
                Registreeru
              </Button>
            </Box>
          </Box>
        </CardContent>
      </Card>
    </Container>
  );
};

export default Login;
