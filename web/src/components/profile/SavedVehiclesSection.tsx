import {
  Add as AddIcon,
  DeleteOutline as DeleteIcon,
  DirectionsCar as DirectionsCarIcon,
  Edit as EditIcon,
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
import type { CreateUpdateVehicleModel, VehicleModel } from "../../api/types";
import { CVehicles } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { BaseService } from "../../services/BaseService";
import Errors from "../Errors";

interface VehicleDraft {
  id?: string;
  make: string;
  model: string;
  number: string;
}

const EMPTY_DRAFT: VehicleDraft = {
  make: "",
  model: "",
  number: "",
};

const SavedVehiclesSection = () => {
  const { t } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [vehicles, setVehicles] = useState<VehicleModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);
  const [draft, setDraft] = useState<VehicleDraft>(EMPTY_DRAFT);
  const [numberError, setNumberError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  const [deleteTarget, setDeleteTarget] = useState<VehicleModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);

  const loadVehicles = useCallback(async () => {
    if (!auth.token) {
      setLoading(false);
      return;
    }
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setLoadError(null);
    const res = await BaseService.getPaged<VehicleModel>(
      `${CVehicles}?page=1&pageSize=50`,
      auth.token,
      controller.signal
    );
    if (controller.signal.aborted || res.aborted) {
      return;
    }
    if (res.ok && res.data) {
      setVehicles(res.data.items);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [auth.token]);

  useEffect(() => {
    void loadVehicles();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadVehicles, connectivityRetryTick]);

  const openAddDialog = () => {
    setDraft(EMPTY_DRAFT);
    setNumberError(null);
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const openEditDialog = (vehicle: VehicleModel) => {
    setDraft({
      id: vehicle.id,
      make: vehicle.make ?? "",
      model: vehicle.model ?? "",
      number: vehicle.number ?? "",
    });
    setNumberError(null);
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const handleSave = async (e: FormEvent) => {
    e.preventDefault();
    if (!auth.token) return;

    const trimmedNumber = draft.number.trim();
    if (!trimmedNumber) {
      setNumberError(t("validation.vehicleNumberRequired"));
      return;
    }
    setNumberError(null);
    setSaving(true);
    setDialogErrors([]);

    const payload: CreateUpdateVehicleModel = {
      id: draft.id,
      make: draft.make.trim() || null,
      model: draft.model.trim() || null,
      number: trimmedNumber,
    };

    const res = draft.id
      ? await BaseService.put(CVehicles, draft.id, payload, auth.token)
      : await BaseService.post<VehicleModel>(payload, CVehicles, auth.token);

    setSaving(false);
    if (res.ok) {
      setDialogOpen(false);
      setFeedback(t("profile.vehicles.savedSuccess"));
      await loadVehicles();
    } else {
      setDialogErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.vehicles.saveFailed")]
      );
    }
  };

  const handleConfirmDelete = async () => {
    if (!auth.token || !deleteTarget?.id) return;
    setDeleting(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await BaseService.delete(CVehicles, deleteTarget.id, auth.token);
    setDeleting(false);
    setDeleteTarget(null);

    if (res.ok) {
      setFeedback(t("profile.vehicles.deletedSuccess"));
      await loadVehicles();
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0
          ? res.messages
          : [t("profile.vehicles.deleteFailed")]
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
            {t("profile.vehicles.title")}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t("profile.vehicles.subtitle")}
          </Typography>
        </Box>
        <Button variant="contained" size="small" startIcon={<AddIcon />} onClick={openAddDialog}>
          {t("profile.vehicles.addButton")}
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
              <Button color="inherit" size="small" onClick={() => void loadVehicles()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.vehicles.loadFailed")}
          </Alert>
        )
      ) : vehicles.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 2 }}>
          {t("profile.vehicles.empty")}
        </Typography>
      ) : (
        <List disablePadding>
          {vehicles.map((vehicle) => {
            const label =
              [vehicle.make, vehicle.model].filter(Boolean).join(" ") || t("common.vehicle");
            return (
              <ListItem
                key={vehicle.id}
                divider
                secondaryAction={
                  <Stack direction="row" spacing={0.5}>
                    <Tooltip title={t("common.edit")}>
                      <IconButton
                        edge="end"
                        aria-label={`${t("common.edit")} ${label}`}
                        onClick={() => openEditDialog(vehicle)}
                      >
                        <EditIcon fontSize="small" />
                      </IconButton>
                    </Tooltip>
                    <Tooltip title={t("common.delete")}>
                      <IconButton
                        edge="end"
                        color="error"
                        aria-label={`${t("common.delete")} ${label}`}
                        onClick={() => setDeleteTarget(vehicle)}
                      >
                        <DeleteIcon fontSize="small" />
                      </IconButton>
                    </Tooltip>
                  </Stack>
                }
              >
                <ListItemIcon sx={{ minWidth: 40 }}>
                  <DirectionsCarIcon color="action" />
                </ListItemIcon>
                <ListItemText primary={label} secondary={vehicle.number} />
              </ListItem>
            );
          })}
        </List>
      )}

      <Dialog
        open={dialogOpen}
        onClose={() => (saving ? undefined : setDialogOpen(false))}
        fullWidth
        maxWidth="xs"
        aria-labelledby="vehicle-dialog-title"
      >
        <Box component="form" noValidate onSubmit={(e) => void handleSave(e)}>
          <DialogTitle id="vehicle-dialog-title">
            {draft.id ? t("profile.vehicles.editTitle") : t("profile.vehicles.addTitle")}
          </DialogTitle>
          <DialogContent>
            {dialogErrors.length > 0 ? <Errors messages={dialogErrors} /> : null}
            <Stack spacing={2} sx={{ mt: 1 }}>
              <TextField
                label={t("ads.fields.vehicleMake")}
                value={draft.make}
                onChange={(e) => setDraft((prev) => ({ ...prev, make: e.target.value }))}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
              />
              <TextField
                label={t("ads.fields.vehicleModel")}
                value={draft.model}
                onChange={(e) => setDraft((prev) => ({ ...prev, model: e.target.value }))}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
              />
              <TextField
                required
                label={t("ads.fields.vehicleNumber")}
                value={draft.number}
                onChange={(e) => {
                  setDraft((prev) => ({ ...prev, number: e.target.value }));
                  if (numberError) setNumberError(null);
                }}
                error={Boolean(numberError)}
                helperText={numberError ?? undefined}
                fullWidth
                size="small"
                inputProps={{ maxLength: 32 }}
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
        aria-labelledby="delete-vehicle-dialog-title"
      >
        <DialogTitle id="delete-vehicle-dialog-title">
          {t("profile.vehicles.deleteDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>{t("profile.vehicles.deleteDialogDescription")}</DialogContentText>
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

export default SavedVehiclesSection;
