import AddIcon from "@mui/icons-material/Add";
import DeleteIcon from "@mui/icons-material/DeleteOutline";
import DirectionsCarIcon from "@mui/icons-material/DirectionsCar";
import EditIcon from "@mui/icons-material/Edit";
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
import type { CreateUpdateVehicleModel, UpdateVehicleRequest, VehicleModel } from "../../api/types";
import { CVehicles } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { BaseService } from "../../services/BaseService";
import { createVehicleSchema, type VehicleFormValues } from "../../validation/schemas";
import Errors from "../Errors";

const SavedVehiclesSection = () => {
  const { t, i18n } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [vehicles, setVehicles] = useState<VehicleModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | undefined>(undefined);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);

  const [deleteTarget, setDeleteTarget] = useState<VehicleModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = getUserIdFromToken(auth.token);

  const schema = useMemo(() => createVehicleSchema(t), [t]);
  const {
    register,
    handleSubmit,
    reset,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<VehicleFormValues>({
    resolver: zodResolver(schema),
    defaultValues: { make: "", model: "", color: "", defaultSeatCount: null, number: "" },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof VehicleFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const loadVehicles = useCallback(async () => {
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
    const res = await BaseService.getPaged<VehicleModel>(
      `${CVehicles}?page=1&pageSize=50`,
      token,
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
  }, [currentUserId, hasToken]);

  useEffect(() => {
    void loadVehicles();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadVehicles, connectivityRetryTick]);

  const openAddDialog = () => {
    setEditingId(undefined);
    reset({ make: "", model: "", color: "", defaultSeatCount: null, number: "" });
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const openEditDialog = (vehicle: VehicleModel) => {
    setEditingId(vehicle.id);
    reset({
      make: vehicle.make ?? "",
      model: vehicle.model ?? "",
      color: vehicle.color ?? "",
      defaultSeatCount: vehicle.defaultSeatCount ?? null,
      number: vehicle.number ?? "",
    });
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const onSave = async (values: VehicleFormValues) => {
    const token = tokenRef.current;
    if (!token) return;
    setDialogErrors([]);

    const normalizedSeatCount =
      typeof values.defaultSeatCount === "number" && Number.isFinite(values.defaultSeatCount)
        ? values.defaultSeatCount
        : null;

    const res = editingId
      ? await BaseService.put(
          CVehicles,
          editingId,
          {
            id: editingId,
            make: values.make?.trim() || null,
            model: values.model?.trim() || null,
            color: values.color?.trim() || null,
            defaultSeatCount: normalizedSeatCount,
            number: values.number.trim(),
          } satisfies UpdateVehicleRequest,
          token
        )
      : await BaseService.post<VehicleModel>(
          {
            make: values.make?.trim() || null,
            model: values.model?.trim() || null,
            color: values.color?.trim() || null,
            defaultSeatCount: normalizedSeatCount,
            number: values.number.trim(),
          } satisfies CreateUpdateVehicleModel,
          CVehicles,
          token
        );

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
    const token = tokenRef.current;
    if (!token || !deleteTarget?.id) return;
    setDeleting(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await BaseService.delete(CVehicles, deleteTarget.id, token);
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
            const secondaryParts = [
              vehicle.number,
              vehicle.color?.trim() || null,
              typeof vehicle.defaultSeatCount === "number"
                ? t("profile.vehicles.defaultSeatsBadge", { count: vehicle.defaultSeatCount })
                : null,
            ].filter(Boolean);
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
                <ListItemText primary={label} secondary={secondaryParts.join(" • ")} />
              </ListItem>
            );
          })}
        </List>
      )}

      <Dialog
        open={dialogOpen}
        onClose={() => (isSubmitting ? undefined : setDialogOpen(false))}
        fullWidth
        maxWidth="xs"
        aria-labelledby="vehicle-dialog-title"
      >
        <Box component="form" noValidate onSubmit={handleSubmit(onSave)}>
          <DialogTitle id="vehicle-dialog-title">
            {editingId ? t("profile.vehicles.editTitle") : t("profile.vehicles.addTitle")}
          </DialogTitle>
          <DialogContent>
            {dialogErrors.length > 0 ? <Errors messages={dialogErrors} /> : null}
            <Stack spacing={2} sx={{ mt: 1 }}>
              <TextField
                label={t("ads.fields.vehicleMake")}
                fullWidth
                size="small"
                error={Boolean(errors.make)}
                helperText={errors.make?.message}
                inputProps={{ maxLength: 128 }}
                {...register("make")}
              />
              <TextField
                label={t("ads.fields.vehicleModel")}
                fullWidth
                size="small"
                error={Boolean(errors.model)}
                helperText={errors.model?.message}
                inputProps={{ maxLength: 128 }}
                {...register("model")}
              />
              <TextField
                required
                label={t("ads.fields.vehicleNumber")}
                fullWidth
                size="small"
                error={Boolean(errors.number)}
                helperText={errors.number?.message}
                inputProps={{ maxLength: 32 }}
                {...register("number")}
              />
              <TextField
                label={t("ads.fields.vehicleColor")}
                fullWidth
                size="small"
                error={Boolean(errors.color)}
                helperText={errors.color?.message}
                inputProps={{ maxLength: 64 }}
                {...register("color")}
              />
              <TextField
                type="number"
                label={t("ads.fields.vehicleDefaultSeats")}
                fullWidth
                size="small"
                error={Boolean(errors.defaultSeatCount)}
                helperText={errors.defaultSeatCount?.message}
                inputProps={{ min: 1, max: 50, step: 1 }}
                {...register("defaultSeatCount", {
                  setValueAs: (val) =>
                    val === "" || val === null || val === undefined ? null : Number(val),
                })}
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
