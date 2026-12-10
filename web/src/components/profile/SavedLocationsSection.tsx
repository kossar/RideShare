import AddIcon from "@mui/icons-material/Add";
import DeleteIcon from "@mui/icons-material/DeleteOutline";
import EditIcon from "@mui/icons-material/Edit";
import LocationOnIcon from "@mui/icons-material/LocationOn";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  IconButton,
  List,
  ListItem,
  ListItemIcon,
  ListItemText,
  Skeleton,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { CreateUpdateLocationModel, GeocodeSuggestionModel } from "../../api/types";
import { CLocations } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { BaseService } from "../../services/BaseService";
import { createLocationSchema, type LocationFormValues } from "../../validation/schemas";
import Errors from "../Errors";
import LocationAutocomplete from "../LocationAutocomplete";

const SavedLocationsSection = () => {
  const { t, i18n } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [locations, setLocations] = useState<CreateUpdateLocationModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | undefined>(undefined);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);

  const [deleteTarget, setDeleteTarget] = useState<CreateUpdateLocationModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = getUserIdFromToken(auth.token);

  const schema = useMemo(() => createLocationSchema(t), [t]);
  const {
    register,
    handleSubmit,
    reset,
    setValue,
    getValues,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<LocationFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      country: t("common.defaultCountry"),
      province: "",
      city: "",
      address: "",
      description: "",
      latitude: null,
      longitude: null,
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof LocationFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const loadLocations = useCallback(async () => {
    const token = tokenRef.current;
    if (!hasToken || !token || getUserIdFromToken(token) !== currentUserId) {
      setLoading(false);
      return;
    }
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setLoadError(null);
    const res = await BaseService.getPaged<CreateUpdateLocationModel>(
      `${CLocations}?page=1&pageSize=50`,
      token,
      controller.signal
    );
    if (controller.signal.aborted || res.aborted) {
      return;
    }
    if (res.ok && res.data) {
      setLocations(res.data.items);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [currentUserId, hasToken]);

  useEffect(() => {
    void loadLocations();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadLocations, connectivityRetryTick]);

  const openAddDialog = () => {
    setEditingId(undefined);
    reset({
      country: t("common.defaultCountry"),
      province: "",
      city: "",
      address: "",
      description: "",
      latitude: null,
      longitude: null,
    });
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const openEditDialog = (location: CreateUpdateLocationModel) => {
    setEditingId(location.id ?? undefined);
    reset({
      country: location.country?.trim() || t("common.defaultCountry"),
      province: location.province ?? "",
      city: location.city ?? "",
      address: location.address ?? "",
      description: location.description ?? "",
      latitude: location.latitude ?? null,
      longitude: location.longitude ?? null,
    });
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const handleSelectSuggestion = (suggestion: GeocodeSuggestionModel) => {
    setValue(
      "country",
      suggestion.country?.trim() || getValues("country") || t("common.defaultCountry"),
      { shouldValidate: true }
    );
    setValue("province", suggestion.province ?? "");
    setValue("city", suggestion.city ?? getValues("city"), { shouldValidate: true });
    setValue("address", suggestion.address ?? suggestion.displayName ?? getValues("address"), {
      shouldValidate: true,
    });
    setValue("latitude", suggestion.latitude ?? null);
    setValue("longitude", suggestion.longitude ?? null);
  };

  const onSave = async (values: LocationFormValues) => {
    const token = tokenRef.current;
    if (!token) return;
    setDialogErrors([]);

    const payload: CreateUpdateLocationModel = {
      id: editingId,
      country: values.country.trim() || t("common.defaultCountry"),
      province: values.province?.trim() || null,
      city: values.city.trim(),
      address: values.address.trim(),
      description: values.description?.trim() || null,
      latitude: values.latitude ?? null,
      longitude: values.longitude ?? null,
    };

    const res = editingId
      ? await BaseService.put(CLocations, editingId, payload, token)
      : await BaseService.post<CreateUpdateLocationModel>(payload, CLocations, token);

    if (res.ok) {
      setDialogOpen(false);
      setFeedback(t("profile.locations.savedSuccess"));
      await loadLocations();
    } else {
      setDialogErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.locations.saveFailed")]
      );
    }
  };

  const handleConfirmDelete = async () => {
    const token = tokenRef.current;
    if (!token || !deleteTarget?.id) return;
    setDeleting(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await BaseService.delete(CLocations, deleteTarget.id, token);
    setDeleting(false);
    setDeleteTarget(null);

    if (res.ok) {
      setFeedback(t("profile.locations.deletedSuccess"));
      await loadLocations();
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0
          ? res.messages
          : [t("profile.locations.deleteFailed")]
      );
    }
  };

  const cityField = register("city");
  const addressField = register("address");

  return (
    <Box px={2} py={1}>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={1.5}
        sx={{ mb: 2 }}
      >
        <Box>
          <Typography variant="h6" component="h2">
            {t("profile.locations.title")}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t("profile.locations.subtitle")}
          </Typography>
        </Box>
        <Button variant="contained" size="small" startIcon={<AddIcon />} onClick={openAddDialog}>
          {t("profile.locations.addButton")}
        </Button>
      </Stack>

      {feedback ? (
        <Alert severity="success" onClose={() => setFeedback(null)} sx={{ mb: 2 }}>
          {feedback}
        </Alert>
      ) : null}

      {actionErrors.length > 0 ? <Errors messages={actionErrors} /> : null}

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rounded" height={56} />
          <Skeleton variant="rounded" height={56} />
        </Stack>
      ) : loadError !== null ? (
        serverUnreachable ? null : (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void loadLocations()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.locations.loadFailed")}
          </Alert>
        )
      ) : locations.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 2 }}>
          {t("profile.locations.empty")}
        </Typography>
      ) : (
        <List disablePadding>
          {locations.map((loc) => {
            const primary = [loc.city, loc.address].filter(Boolean).join(", ");
            const secondary = [loc.province, loc.country, loc.description]
              .filter(Boolean)
              .join(" · ");
            return (
              <ListItem
                key={loc.id}
                divider
                secondaryAction={
                  <Stack direction="row" spacing={0.5}>
                    <Tooltip title={t("common.edit")}>
                      <IconButton
                        edge="end"
                        aria-label={`${t("common.edit")} ${primary}`}
                        onClick={() => openEditDialog(loc)}
                      >
                        <EditIcon fontSize="small" />
                      </IconButton>
                    </Tooltip>
                    <Tooltip title={t("common.delete")}>
                      <IconButton
                        edge="end"
                        color="error"
                        aria-label={`${t("common.delete")} ${primary}`}
                        onClick={() => setDeleteTarget(loc)}
                      >
                        <DeleteIcon fontSize="small" />
                      </IconButton>
                    </Tooltip>
                  </Stack>
                }
              >
                <ListItemIcon sx={{ minWidth: 40 }}>
                  <LocationOnIcon color="action" />
                </ListItemIcon>
                <ListItemText primary={primary} secondary={secondary || undefined} />
              </ListItem>
            );
          })}
        </List>
      )}

      <Dialog
        open={dialogOpen}
        onClose={() => (isSubmitting ? undefined : setDialogOpen(false))}
        fullWidth
        maxWidth="sm"
        aria-labelledby="location-dialog-title"
      >
        <Box component="form" noValidate onSubmit={handleSubmit(onSave)}>
          <DialogTitle id="location-dialog-title">
            {editingId ? t("profile.locations.editTitle") : t("profile.locations.addTitle")}
          </DialogTitle>
          <DialogContent>
            {dialogErrors.length > 0 ? <Errors messages={dialogErrors} /> : null}
            <Stack spacing={2} sx={{ mt: 1 }}>
              <LocationAutocomplete onSelectSuggestion={handleSelectSuggestion} />
              <TextField
                required
                label={t("ads.fields.country")}
                InputLabelProps={{ shrink: true }}
                error={Boolean(errors.country)}
                helperText={errors.country?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
                {...register("country")}
              />
              <TextField
                label={t("ads.fields.province")}
                InputLabelProps={{ shrink: true }}
                error={Boolean(errors.province)}
                helperText={errors.province?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
                {...register("province")}
              />
              <TextField
                required
                label={t("ads.fields.city")}
                InputLabelProps={{ shrink: true }}
                error={Boolean(errors.city)}
                helperText={errors.city?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
                {...cityField}
                onChange={(e) => {
                  void cityField.onChange(e);
                  setValue("latitude", null);
                  setValue("longitude", null);
                }}
              />
              <TextField
                required
                label={t("ads.fields.address")}
                InputLabelProps={{ shrink: true }}
                error={Boolean(errors.address)}
                helperText={errors.address?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 256 }}
                {...addressField}
                onChange={(e) => {
                  void addressField.onChange(e);
                  setValue("latitude", null);
                  setValue("longitude", null);
                }}
              />
              <TextField
                label={t("ads.fields.description")}
                error={Boolean(errors.description)}
                helperText={errors.description?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 512 }}
                {...register("description")}
              />
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setDialogOpen(false)} disabled={isSubmitting}>
              {t("common.cancel")}
            </Button>
            <Button
              type="submit"
              variant="contained"
              disabled={isSubmitting}
              startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
            >
              {t("common.save")}
            </Button>
          </DialogActions>
        </Box>
      </Dialog>

      <Dialog
        open={Boolean(deleteTarget)}
        onClose={() => (deleting ? undefined : setDeleteTarget(null))}
        aria-labelledby="delete-location-dialog-title"
      >
        <DialogTitle id="delete-location-dialog-title">
          {t("profile.locations.deleteDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>{t("profile.locations.deleteDialogDescription")}</DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)} disabled={deleting}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmDelete()}
            color="error"
            variant="contained"
            disabled={deleting}
            startIcon={deleting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("common.delete")}
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  );
};

export default SavedLocationsSection;
