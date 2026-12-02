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
import { useContext, useState } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import Errors from "../../components/Errors";
import { CRegister } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { saveAuthState } from "../../helpers/authStorage";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { BaseService } from "../../services/BaseService";
import { IAuth } from "../../types/IAuth";
import { IMessages } from "../../types/IMessages";
import { RegisterFormValues, registerSchema } from "../../validation/schemas";

const Register = () => {
  const appState = useContext(AppContext);
  const [rememberMe, setRememberMe] = useState(true);
  const [displayBackEndErrors, setDisplayBackEndErrors] = useState(false);
  const [errorMessages, setErrorMessages] = useState(ValidationInitializer.initMessages());
  const navigate = useNavigate();

  const {
    register,
    handleSubmit,
    formState: { errors, isSubmitting },
  } = useForm<RegisterFormValues>({
    resolver: zodResolver(registerSchema),
    defaultValues: {
      firstname: "",
      lastname: "",
      phoneNumber: "",
      email: "",
      password: "",
      passwordConfirmation: "",
    },
  });

  const onSubmit = async (values: RegisterFormValues) => {
    setDisplayBackEndErrors(false);
    const result = await BaseService.post<IAuth | IMessages>(values, CRegister);
    if (result.ok && result.data) {
      const newState = result.data as IAuth;
      appState.setState(newState);
      saveAuthState(newState, rememberMe);
      navigate("/");
    } else {
      setDisplayBackEndErrors(true);
      setErrorMessages({ messages: result.messages ?? ["Registreerimine ebaõnnestus."] });
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            Registreeru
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
              label="Eesnimi"
              variant="standard"
              fullWidth
              error={Boolean(errors.firstname)}
              helperText={errors.firstname?.message}
              {...register("firstname")}
            />
            <TextField
              required
              id="register-LastName"
              label="Perekonnanimi"
              variant="standard"
              fullWidth
              error={Boolean(errors.lastname)}
              helperText={errors.lastname?.message}
              {...register("lastname")}
            />
            <TextField
              required
              id="phone-number"
              label="Telefon"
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
              id="register-password"
              label="Parool"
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
              label="Parooli kinnitus"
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
                label="Jäta mind meelde"
              />
            </FormGroup>
            {displayBackEndErrors ? <Errors messages={errorMessages.messages} /> : null}
            <Button
              variant="contained"
              type="submit"
              size="large"
              sx={{ my: 2 }}
              fullWidth
              disabled={isSubmitting}
              startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
            >
              Registreeru
            </Button>
            <Box>
              <Divider />
              <Typography variant="h6" gutterBottom component="p" my={2}>
                Konto juba olemas?
              </Typography>
              <Button component={RouterLink} to="/identity/login" variant="contained" size="medium">
                Logi sisse
              </Button>
            </Box>
          </Box>
        </CardContent>
      </Card>
    </Container>
  );
};

export default Register;
