import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CircularProgress,
  Container,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  Skeleton,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useState } from "react";
import { useForm } from "react-hook-form";
import { useNavigate } from "react-router-dom";
import Errors from "../../components/Errors";
import { AppContext } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { AccountService } from "../../services/AccountService";
import { ProfileFormValues, profileSchema } from "../../validation/schemas";

const Profile = () => {
  const appState = useContext(AppContext);
  const navigate = useNavigate();

  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [backendErrors, setBackendErrors] = useState<string[]>([]);
  const [saveSuccess, setSaveSuccess] = useState(false);
  const [deleteDialogOpen, setDeleteDialogOpen] = useState(false);
  const [deleting, setDeleting] = useState(false);

  const {
    register,
    handleSubmit,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<ProfileFormValues>({
    resolver: zodResolver(profileSchema),
    defaultValues: {
      firstName: "",
      lastName: "",
      email: "",
      phoneNumber: "",
    },
  });

  const loadProfile = useCallback(async () => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }
    setLoading(true);
    setLoadError(null);
    const result = await AccountService.getProfile(token);
    if (result.ok && result.data) {
      reset({
        firstName: result.data.firstName ?? "",
        lastName: result.data.lastName ?? "",
        email: result.data.email ?? "",
        phoneNumber: result.data.phoneNumber ?? "",
      });
    } else {
      setLoadError(result.messages?.join(" ") ?? "Profiili laadimine ebaõnnestus.");
    }
    setLoading(false);
  }, [appState.auth.token, reset]);

  useEffect(() => {
    void loadProfile();
  }, [loadProfile]);

  const onSubmit = async (values: ProfileFormValues) => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }
    setBackendErrors([]);
    setSaveSuccess(false);

    const result = await AccountService.updateProfile(
      {
        firstName: values.firstName.trim(),
        lastName: values.lastName.trim(),
        email: values.email.trim(),
        phoneNumber: values.phoneNumber?.trim() || null,
      },
      token
    );

    if (result.ok && result.data) {
      const updatedFirstName = result.data.firstName ?? values.firstName.trim();
      const updatedLastName = result.data.lastName ?? values.lastName.trim();
      appState.setState({
        ...appState.auth,
        firstname: updatedFirstName,
        lastname: updatedLastName,
      });
      reset({
        firstName: updatedFirstName,
        lastName: updatedLastName,
        email: result.data.email ?? values.email.trim(),
        phoneNumber: result.data.phoneNumber ?? "",
      });
      setSaveSuccess(true);
    } else {
      setBackendErrors(result.messages ?? ["Profiili salvestamine ebaõnnestus."]);
    }
  };

  const handleConfirmDelete = async () => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }
    setDeleting(true);
    setBackendErrors([]);
    const result = await AccountService.deleteProfile(token);
    setDeleting(false);
    setDeleteDialogOpen(false);

    if (result.ok) {
      appState.setState(EMPTY_AUTH);
      navigate("/");
    } else {
      setBackendErrors(result.messages ?? ["Konto kustutamine ebaõnnestus."]);
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" gutterBottom px={2}>
            Minu profiil
          </Typography>

          {loading ? (
            <Stack spacing={2} px={2} py={1}>
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
            </Stack>
          ) : loadError ? (
            <Box px={2} py={1}>
              <Alert
                severity="error"
                action={
                  <Button color="inherit" size="small" onClick={() => void loadProfile()}>
                    Proovi uuesti
                  </Button>
                }
              >
                {loadError}
              </Alert>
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
              {saveSuccess ? (
                <Alert severity="success" sx={{ mb: 2 }}>
                  Profiili andmed on salvestatud.
                </Alert>
              ) : null}

              <TextField
                required
                id="profile-firstName"
                label="Eesnimi"
                variant="standard"
                fullWidth
                error={Boolean(errors.firstName)}
                helperText={errors.firstName?.message}
                {...register("firstName")}
              />
              <TextField
                required
                id="profile-lastName"
                label="Perekonnanimi"
                variant="standard"
                fullWidth
                error={Boolean(errors.lastName)}
                helperText={errors.lastName?.message}
                {...register("lastName")}
              />
              <TextField
                id="profile-phoneNumber"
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
                id="profile-email"
                label="E-mail"
                type="email"
                variant="standard"
                fullWidth
                error={Boolean(errors.email)}
                helperText={errors.email?.message}
                {...register("email")}
              />

              {backendErrors.length > 0 ? <Errors messages={backendErrors} /> : null}

              <Button
                variant="contained"
                type="submit"
                size="large"
                sx={{ my: 2 }}
                fullWidth
                disabled={isSubmitting}
                startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
              >
                Salvesta muudatused
              </Button>

              <Divider sx={{ my: 3 }} />

              <Box>
                <Typography variant="h6" color="error" gutterBottom>
                  Konto kustutamine
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
                  Konto kustutamisel eemaldatakse sinu isikuandmed ja sa ei saa enam sama kontoga
                  sisse logida.
                </Typography>
                <Button
                  variant="outlined"
                  color="error"
                  onClick={() => setDeleteDialogOpen(true)}
                  disabled={deleting}
                >
                  Kustuta konto
                </Button>
              </Box>
            </Box>
          )}
        </CardContent>
      </Card>

      <Dialog
        open={deleteDialogOpen}
        onClose={() => (deleting ? undefined : setDeleteDialogOpen(false))}
        aria-labelledby="delete-account-dialog-title"
      >
        <DialogTitle id="delete-account-dialog-title">Kinnita konto kustutamine</DialogTitle>
        <DialogContent>
          <DialogContentText>
            Kas oled kindel, et soovid oma konto jäädavalt kustutada? Sinu isikuandmed
            anonümiseeritakse ja sind logitakse välja.
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteDialogOpen(false)} disabled={deleting}>
            Tühista
          </Button>
          <Button
            onClick={() => void handleConfirmDelete()}
            color="error"
            variant="contained"
            disabled={deleting}
            startIcon={deleting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            Kustuta jäädavalt
          </Button>
        </DialogActions>
      </Dialog>
    </Container>
  );
};

export default Profile;
