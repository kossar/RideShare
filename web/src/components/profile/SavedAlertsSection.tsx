import AddIcon from "@mui/icons-material/Add";
import DeleteIcon from "@mui/icons-material/DeleteOutline";
import AlertIcon from "@mui/icons-material/NotificationsActiveOutlined";
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControl,
  IconButton,
  InputLabel,
  List,
  ListItem,
  ListItemIcon,
  ListItemText,
  MenuItem,
  Select,
  Skeleton,
  Stack,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { SavedAlertModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { AlertService } from "../../services/AlertService";
import { createSavedAlertSchema, type SavedAlertFormValues } from "../../validation/schemas";
import Errors from "../Errors";

function formatAlertRoute(
  alert: SavedAlertModel,
  t: ReturnType<typeof useTranslation>["t"]
): string {
  const origin = alert.originCity?.trim();
  const dest = alert.destinationCity?.trim();
  if (origin && dest) {
    return `${origin} → ${dest}`;
  }
  if (origin) {
    return t("profile.alerts.fromPrefix", { city: origin });
  }
  if (dest) {
    return t("profile.alerts.toPrefix", { city: dest });
  }
  return t("profile.alerts.anyCity");
}

function formatDateOnly(iso?: string | null): string {
  if (!iso) return "";
  return iso.slice(0, 10);
}

const SavedAlertsSection = () => {
  const { t, i18n } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [alerts, setAlerts] = useState<SavedAlertModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);

  const [deleteTarget, setDeleteTarget] = useState<SavedAlertModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = getUserIdFromToken(auth.token);

  const schema = useMemo(() => createSavedAlertSchema(t), [t]);
  const {
    control,
    register,
    handleSubmit,
    reset,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<SavedAlertFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      adType: "Offer",
      originCity: "",
      destinationCity: "",
      fromDate: "",
      toDate: "",
      maxPrice: "",
      minSeats: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof SavedAlertFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const loadAlerts = useCallback(async () => {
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
    const res = await AlertService.getAll(token, 1, 50, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }
    if (res.ok && res.data) {
      setAlerts(res.data.items);
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [currentUserId, hasToken]);

  useEffect(() => {
    void loadAlerts();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadAlerts, connectivityRetryTick]);

  const openAddDialog = () => {
    reset({
      adType: "Offer",
      originCity: "",
      destinationCity: "",
      fromDate: "",
      toDate: "",
      maxPrice: "",
      minSeats: "",
    });
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const onSave = async (values: SavedAlertFormValues) => {
    const token = tokenRef.current;
    if (!token) return;
    setDialogErrors([]);

    const parsedMaxPrice = values.maxPrice?.trim() ? Number(values.maxPrice.trim()) : null;
    const parsedMinSeats = values.minSeats?.trim()
      ? Number.parseInt(values.minSeats.trim(), 10)
      : null;

    const res = await AlertService.create(
      {
        adType: values.adType,
        originCity: values.originCity?.trim() || null,
        destinationCity: values.destinationCity?.trim() || null,
        fromDate: values.fromDate?.trim() || null,
        toDate: values.toDate?.trim() || null,
        maxPrice: parsedMaxPrice,
        minSeats: parsedMinSeats,
      },
      token
    );

    if (res.ok) {
      setDialogOpen(false);
      setFeedback(t("profile.alerts.savedSuccess"));
      await loadAlerts();
    } else {
      setDialogErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.alerts.saveFailed")]
      );
    }
  };

  const handleConfirmDelete = async () => {
    const token = tokenRef.current;
    if (!token || !deleteTarget?.id) return;
    setDeleting(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await AlertService.remove(deleteTarget.id, token);
    setDeleting(false);
    setDeleteTarget(null);

    if (res.ok) {
      setFeedback(t("profile.alerts.deletedSuccess"));
      await loadAlerts();
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.alerts.deleteFailed")]
      );
    }
  };

  const adTypeLabel = (adType?: string | null) => {
    switch (adType) {
      case "Need":
        return t("profile.alerts.adTypeNeed");
      case "Any":
        return t("profile.alerts.adTypeAny");
      default:
        return t("profile.alerts.adTypeOffer");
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
            {t("profile.alerts.title")}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t("profile.alerts.subtitle")}
          </Typography>
        </Box>
        <Button variant="contained" size="small" startIcon={<AddIcon />} onClick={openAddDialog}>
          {t("profile.alerts.addButton")}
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
              <Button color="inherit" size="small" onClick={() => void loadAlerts()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.alerts.loadFailed")}
          </Alert>
        )
      ) : alerts.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 2 }}>
          {t("profile.alerts.empty")}
        </Typography>
      ) : (
        <List disablePadding>
          {alerts.map((alert) => {
            const routeTitle = formatAlertRoute(alert, t);
            const criteriaParts: string[] = [];
            if (alert.fromDate) {
              criteriaParts.push(
                t("profile.alerts.dateFrom", { date: formatDateOnly(alert.fromDate) })
              );
            }
            if (alert.toDate) {
              criteriaParts.push(
                t("profile.alerts.dateTo", { date: formatDateOnly(alert.toDate) })
              );
            }
            if (alert.maxPrice != null) {
              criteriaParts.push(t("profile.alerts.maxPriceSummary", { price: alert.maxPrice }));
            }
            if (alert.minSeats != null) {
              criteriaParts.push(
                t("profile.alerts.minSeatsSummary", {
                  count: alert.minSeats,
                  unit: t("common.seat", { count: alert.minSeats }),
                })
              );
            }

            return (
              <ListItem
                key={alert.id}
                divider
                secondaryAction={
                  <Tooltip title={t("common.delete")}>
                    <IconButton
                      edge="end"
                      color="error"
                      aria-label={`${t("common.delete")} ${routeTitle}`}
                      onClick={() => setDeleteTarget(alert)}
                    >
                      <DeleteIcon fontSize="small" />
                    </IconButton>
                  </Tooltip>
                }
              >
                <ListItemIcon sx={{ minWidth: 40 }}>
                  <AlertIcon color="primary" />
                </ListItemIcon>
                <ListItemText
                  primary={
                    <Stack
                      direction="row"
                      spacing={1}
                      alignItems="center"
                      flexWrap="wrap"
                      useFlexGap
                    >
                      <Typography variant="body1" fontWeight={600}>
                        {routeTitle}
                      </Typography>
                      <Chip label={adTypeLabel(alert.adType)} size="small" variant="outlined" />
                    </Stack>
                  }
                  secondary={criteriaParts.length > 0 ? criteriaParts.join(" · ") : undefined}
                />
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
        aria-labelledby="alert-dialog-title"
      >
        <Box component="form" noValidate onSubmit={handleSubmit(onSave)}>
          <DialogTitle id="alert-dialog-title">{t("profile.alerts.addTitle")}</DialogTitle>
          <DialogContent>
            {dialogErrors.length > 0 ? <Errors messages={dialogErrors} /> : null}
            <Stack spacing={2} sx={{ mt: 1 }}>
              <FormControl fullWidth size="small">
                <InputLabel id="alert-ad-type-label">{t("profile.alerts.adTypeLabel")}</InputLabel>
                <Controller
                  name="adType"
                  control={control}
                  render={({ field }) => (
                    <Select
                      labelId="alert-ad-type-label"
                      id="alert-ad-type-select"
                      label={t("profile.alerts.adTypeLabel")}
                      {...field}
                    >
                      <MenuItem value="Offer">{t("profile.alerts.adTypeOffer")}</MenuItem>
                      <MenuItem value="Need">{t("profile.alerts.adTypeNeed")}</MenuItem>
                      <MenuItem value="Any">{t("profile.alerts.adTypeAny")}</MenuItem>
                    </Select>
                  )}
                />
              </FormControl>
              <TextField
                label={t("ads.filter.originCity")}
                error={Boolean(errors.originCity)}
                helperText={errors.originCity?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
                {...register("originCity")}
              />
              <TextField
                label={t("ads.filter.destinationCity")}
                error={Boolean(errors.destinationCity)}
                helperText={errors.destinationCity?.message}
                fullWidth
                size="small"
                inputProps={{ maxLength: 128 }}
                {...register("destinationCity")}
              />
              <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
                <TextField
                  label={t("ads.filter.fromDate")}
                  type="date"
                  size="small"
                  fullWidth
                  InputLabelProps={{ shrink: true }}
                  error={Boolean(errors.fromDate)}
                  helperText={errors.fromDate?.message}
                  {...register("fromDate")}
                />
                <TextField
                  label={t("ads.filter.toDate")}
                  type="date"
                  size="small"
                  fullWidth
                  InputLabelProps={{ shrink: true }}
                  error={Boolean(errors.toDate)}
                  helperText={errors.toDate?.message}
                  {...register("toDate")}
                />
              </Stack>
              <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
                <TextField
                  label={t("ads.filter.maxPrice")}
                  type="number"
                  size="small"
                  fullWidth
                  inputProps={{ min: 0, step: "0.01" }}
                  error={Boolean(errors.maxPrice)}
                  helperText={errors.maxPrice?.message}
                  {...register("maxPrice")}
                />
                <TextField
                  label={t("ads.filter.minSeats")}
                  type="number"
                  size="small"
                  fullWidth
                  inputProps={{ min: 1, max: 50 }}
                  error={Boolean(errors.minSeats)}
                  helperText={errors.minSeats?.message}
                  {...register("minSeats")}
                />
              </Stack>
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
        aria-labelledby="delete-alert-dialog-title"
      >
        <DialogTitle id="delete-alert-dialog-title">
          {t("profile.alerts.deleteDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>{t("profile.alerts.deleteDialogDescription")}</DialogContentText>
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

export default SavedAlertsSection;
