import {
  Add as AddIcon,
  DeleteOutline as DeleteIcon,
  Edit as EditIcon,
  LocationOn as LocationOnIcon,
} from "@mui/icons-material";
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
import { FormEvent, useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { CreateUpdateLocationModel, GeocodeSuggestionModel } from "../../api/types";
import { CLocations } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import Errors from "../Errors";
import LocationAutocomplete from "../LocationAutocomplete";

interface LocationDraft {
  id?: string;
  country: string;
  province: string;
  city: string;
  address: string;
  description: string;
  latitude: number | null;
  longitude: number | null;
}

const EMPTY_DRAFT: LocationDraft = {
  country: "",
  province: "",
  city: "",
  address: "",
  description: "",
  latitude: null,
  longitude: null,
};

const SavedLocationsSection = () => {
  const { t } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [locations, setLocations] = useState<CreateUpdateLocationModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);
  const [draft, setDraft] = useState<LocationDraft>(EMPTY_DRAFT);
  const [fieldErrors, setFieldErrors] = useState<{ city?: string; address?: string }>({});
  const [saving, setSaving] = useState(false);

  const [deleteTarget, setDeleteTarget] = useState<CreateUpdateLocationModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);

  const loadLocations = useCallback(async () => {
    if (!auth.token) {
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
      auth.token,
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
  }, [auth.token]);

  useEffect(() => {
    void loadLocations();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadLocations, connectivityRetryTick]);

  const openAddDialog = () => {
    setDraft({ ...EMPTY_DRAFT, country: t("common.defaultCountry") });
    setFieldErrors({});
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const openEditDialog = (location: CreateUpdateLocationModel) => {
    setDraft({
      id: location.id ?? undefined,
      country: location.country?.trim() || t("common.defaultCountry"),
      province: location.province ?? "",
      city: location.city ?? "",
      address: location.address ?? "",
      description: location.description ?? "",
      latitude: location.latitude ?? null,
      longitude: location.longitude ?? null,
    });
    setFieldErrors({});
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const handleSelectSuggestion = (suggestion: GeocodeSuggestionModel) => {
    setDraft((prev) => ({
      ...prev,
      country: suggestion.country?.trim() || prev.country || t("common.defaultCountry"),
      province: suggestion.province ?? "",
      city: suggestion.city ?? prev.city,
      address: suggestion.address ?? suggestion.displayName ?? prev.address,
      latitude: suggestion.latitude ?? null,
      longitude: suggestion.longitude ?? null,
    }));
    setFieldErrors({});
  };

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    if (!auth.token) return;

    const nextErrors: { city?: string; address?: string } = {};
    if (!draft.city.trim()) {
      nextErrors.city = t("validation.cityRequired");
    }
    if (!draft.address.trim()) {
      nextErrors.address = t("validation.addressRequired");
    }
    if (Object.keys(nextErrors).length > 0) {
      setFieldErrors(nextErrors);
      return;
    }

    setFieldErrors({});
    setSaving(true);
    setDialogErrors([]);

    const payload: CreateUpdateLocationModel = {
      id: draft.id,
      country: draft.country.trim() || t("common.defaultCountry"),
      province: draft.province.trim() || null,
      city: draft.city.trim(),
      address: draft.address.trim(),
      description: draft.description.trim() || null,
      latitude: draft.latitude,
      longitude: draft.longitude,
    };

    const res = draft.id
      ? await BaseService.put(CLocations, draft.id, payload, auth.token)
      : await BaseService.post<CreateUpdateLocationModel>(payload, CLocations, auth.token);

    setSaving(false);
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
    if (!auth.token || !deleteTarget?.id) return;
    setDeleting(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await BaseService.delete(CLocations, deleteTarget.id, auth.token);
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
        onClose={() => (saving ? undefined : setDialogOpen(false))}
        fullWidth
        maxWidth="sm"
        aria-labelledby="location-dialog-title"
      >
        <Box component="form" noValidate onSubmit={(e) => void handleSave(e)}>
          <DialogTitle id="location-dialog-title">
            {draft.id ? t("profile.locations.editTitle") : t("profile.locations.addTitle")}
          </DialogTitle>
          <DialogContent>
            {dialogErrors.length > 0 ? <Errors messages={dialogErrors} /> : null}
            <Stack spacing={2} sx={{ mt: 1 }}>
              <LocationAutocomplete onSelectSuggestion={handleSelectSuggestion} />
              <TextField
                label={t("ads.fields.country")}
                value={draft.country}
                onChange={(e) => setDraft((prev) => ({ ...prev, country: e.target.value }))}
                helperText={t("wizard.countryHelperText")}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
              />
              <TextField
                label={t("ads.fields.province")}
                value={draft.province}
                onChange={(e) => setDraft((prev) => ({ ...prev, province: e.target.value }))}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
              />
              <TextField
                required
                label={t("ads.fields.city")}
                value={draft.city}
                onChange={(e) => {
                  setDraft((prev) => ({
                    ...prev,
                    city: e.target.value,
                    latitude: null,
                    longitude: null,
                  }));
                  if (fieldErrors.city) setFieldErrors((prev) => ({ ...prev, city: undefined }));
                }}
                error={Boolean(fieldErrors.city)}
                helperText={fieldErrors.city}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
              />
              <TextField
                required
                label={t("ads.fields.address")}
                value={draft.address}
                onChange={(e) => {
                  setDraft((prev) => ({
                    ...prev,
                    address: e.target.value,
                    latitude: null,
                    longitude: null,
                  }));
                  if (fieldErrors.address) {
                    setFieldErrors((prev) => ({ ...prev, address: undefined }));
                  }
                }}
                error={Boolean(fieldErrors.address)}
                helperText={fieldErrors.address}
                fullWidth
                size="small"
                inputProps={{ maxLength: 256 }}
              />
              <TextField
                label={t("ads.fields.description")}
                value={draft.description}
                onChange={(e) => setDraft((prev) => ({ ...prev, description: e.target.value }))}
                fullWidth
                size="small"
                inputProps={{ maxLength: 512 }}
              />
            </Stack>
          </DialogContent>
          <DialogActions>
            <Button onClick={() => setDialogOpen(false)} disabled={saving}>
              {t("common.cancel")}
            </Button>
            <Button
              type="submit"
              variant="contained"
              disabled={saving}
              startIcon={saving ? <CircularProgress size={16} color="inherit" /> : null}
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
