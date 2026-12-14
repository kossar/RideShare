import AddIcon from "@mui/icons-material/Add";
import DeleteIcon from "@mui/icons-material/DeleteOutline";
import EditIcon from "@mui/icons-material/EditOutlined";
import AlertIcon from "@mui/icons-material/NotificationsActiveOutlined";
import VisibilityOutlinedIcon from "@mui/icons-material/VisibilityOutlined";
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
  Switch,
  TextField,
  Tooltip,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { SavedAlertModel, TransportAdListModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { parseNullableLuggageSize, parseNullableTriStateBool } from "../../helpers/alertHelpers";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { AlertService } from "../../services/AlertService";
import { createSavedAlertSchema, type SavedAlertFormValues } from "../../validation/schemas";
import RidePreferenceChips, { hasRidePreferences } from "../ads/RidePreferenceChips";
import Errors from "../Errors";
import ResponsiveActionListItem from "./ResponsiveActionListItem";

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

function boolToSelectValue(value?: boolean | null): "" | "true" | "false" {
  if (value === true) return "true";
  if (value === false) return "false";
  return "";
}

function luggageToSelectValue(
  value?: SavedAlertModel["luggageSize"]
): "" | "None" | "Small" | "Medium" | "Large" {
  if (value === "None" || value === "Small" || value === "Medium" || value === "Large") {
    return value;
  }
  return "";
}

const EMPTY_ALERT_FORM: SavedAlertFormValues = {
  adType: "Offer",
  originCity: "",
  destinationCity: "",
  fromDate: "",
  toDate: "",
  maxPrice: "",
  minSeats: "",
  luggageSize: "",
  petsAllowed: "",
  smokingAllowed: "",
  flexiblePickup: "",
};

const SavedAlertsSection = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [alerts, setAlerts] = useState<SavedAlertModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [dialogOpen, setDialogOpen] = useState(false);
  const [editingAlert, setEditingAlert] = useState<SavedAlertModel | null>(null);
  const [dialogErrors, setDialogErrors] = useState<string[]>([]);
  const [togglingId, setTogglingId] = useState<string | null>(null);

  const [matchesAlert, setMatchesAlert] = useState<SavedAlertModel | null>(null);
  const [matchesLoading, setMatchesLoading] = useState(false);
  const [matchesError, setMatchesError] = useState<string | null>(null);
  const [matchesItems, setMatchesItems] = useState<TransportAdListModel[]>([]);
  const [matchesTotalCount, setMatchesTotalCount] = useState(0);

  const [deleteTarget, setDeleteTarget] = useState<SavedAlertModel | null>(null);
  const [deleting, setDeleting] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const matchesControllerRef = useRef<AbortController | null>(null);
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
    defaultValues: EMPTY_ALERT_FORM,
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
      matchesControllerRef.current?.abort();
    };
  }, [loadAlerts, connectivityRetryTick]);

  const openAddDialog = () => {
    setEditingAlert(null);
    reset(EMPTY_ALERT_FORM);
    setDialogErrors([]);
    setActionErrors([]);
    setFeedback(null);
    setDialogOpen(true);
  };

  const openEditDialog = (alert: SavedAlertModel) => {
    setEditingAlert(alert);
    const normalizedAdType =
      alert.adType === "Need" || alert.adType === "Any" ? alert.adType : "Offer";
    reset({
      adType: normalizedAdType,
      originCity: alert.originCity ?? "",
      destinationCity: alert.destinationCity ?? "",
      fromDate: formatDateOnly(alert.fromDate),
      toDate: formatDateOnly(alert.toDate),
      maxPrice: alert.maxPrice != null ? String(alert.maxPrice) : "",
      minSeats: alert.minSeats != null ? String(alert.minSeats) : "",
      luggageSize: luggageToSelectValue(alert.luggageSize),
      petsAllowed: boolToSelectValue(alert.petsAllowed),
      smokingAllowed: boolToSelectValue(alert.smokingAllowed),
      flexiblePickup: boolToSelectValue(alert.flexiblePickup),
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

    const payload = {
      adType: values.adType,
      originCity: values.originCity?.trim() || null,
      destinationCity: values.destinationCity?.trim() || null,
      fromDate: values.fromDate?.trim() || null,
      toDate: values.toDate?.trim() || null,
      maxPrice: parsedMaxPrice,
      minSeats: parsedMinSeats,
      luggageSize: parseNullableLuggageSize(values.luggageSize),
      petsAllowed: parseNullableTriStateBool(values.petsAllowed),
      smokingAllowed: parseNullableTriStateBool(values.smokingAllowed),
      flexiblePickup: parseNullableTriStateBool(values.flexiblePickup),
    };

    const res = editingAlert?.id
      ? await AlertService.update(editingAlert.id, payload, token)
      : await AlertService.create(payload, token);

    if (res.ok) {
      setDialogOpen(false);
      setEditingAlert(null);
      setFeedback(
        editingAlert ? t("profile.alerts.updatedSuccess") : t("profile.alerts.savedSuccess")
      );
      await loadAlerts();
    } else {
      setDialogErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.alerts.saveFailed")]
      );
    }
  };

  const handleToggleActive = async (alert: SavedAlertModel) => {
    const token = tokenRef.current;
    if (!token || !alert.id) return;
    const nextIsActive = !alert.isActive;
    setTogglingId(alert.id);
    setActionErrors([]);
    setFeedback(null);

    const res = await AlertService.setActive(alert.id, nextIsActive, token);
    setTogglingId(null);

    if (res.ok && res.data) {
      setAlerts((prev) => prev.map((a) => (a.id === alert.id ? res.data! : a)));
      setFeedback(
        nextIsActive ? t("profile.alerts.resumedSuccess") : t("profile.alerts.pausedSuccess")
      );
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.alerts.toggleFailed")]
      );
    }
  };

  const handleOpenMatches = async (alert: SavedAlertModel) => {
    const token = tokenRef.current;
    if (!token || !alert.id) return;
    matchesControllerRef.current?.abort();
    const controller = new AbortController();
    matchesControllerRef.current = controller;

    setMatchesAlert(alert);
    setMatchesLoading(true);
    setMatchesError(null);
    setMatchesItems([]);
    setMatchesTotalCount(0);

    const res = await AlertService.getMatches(alert.id, token, 1, 20, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }
    if (res.ok && res.data) {
      setMatchesItems(res.data.items);
      setMatchesTotalCount(res.data.totalCount);
    } else {
      setMatchesError(
        res.messages?.filter(Boolean).join(" ") || t("profile.alerts.matchesLoadFailed")
      );
    }
    setMatchesLoading(false);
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

            const matchCount = alert.matchingActiveCount ?? 0;

            return (
              <ListItem
                key={alert.id}
                divider
                alignItems="flex-start"
                sx={{
                  opacity: alert.isActive === false ? 0.72 : 1,
                  pr: { xs: 1, sm: 2 },
                }}
              >
                <ListItemIcon sx={{ minWidth: 40, mt: 0.5 }}>
                  <AlertIcon color={alert.isActive === false ? "disabled" : "primary"} />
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
                      {alert.isActive === false ? (
                        <Chip
                          label={t("profile.alerts.pausedBadge")}
                          size="small"
                          color="default"
                        />
                      ) : null}
                      <Chip
                        clickable
                        size="small"
                        color={matchCount > 0 ? "success" : "default"}
                        variant={matchCount > 0 ? "filled" : "outlined"}
                        icon={<VisibilityOutlinedIcon fontSize="small" />}
                        label={t("profile.alerts.viewMatches", { count: matchCount })}
                        onClick={() => void handleOpenMatches(alert)}
                      />
                    </Stack>
                  }
                  secondary={
                    <Stack spacing={0.75} sx={{ mt: 0.5 }}>
                      {criteriaParts.length > 0 ? (
                        <Typography variant="body2" color="text.secondary" component="span">
                          {criteriaParts.join(" · ")}
                        </Typography>
                      ) : null}
                      {hasRidePreferences(alert) ? (
                        <RidePreferenceChips preferences={alert} size="small" />
                      ) : null}
                    </Stack>
                  }
                  secondaryTypographyProps={{ component: "div" }}
                />
                <Stack direction="row" spacing={0.5} alignItems="center" sx={{ ml: 1 }}>
                  <Tooltip
                    title={
                      alert.isActive === false
                        ? t("profile.alerts.resumeTooltip")
                        : t("profile.alerts.pauseTooltip")
                    }
                  >
                    <Switch
                      size="small"
                      checked={alert.isActive !== false}
                      disabled={togglingId === alert.id}
                      onChange={() => void handleToggleActive(alert)}
                      inputProps={{
                        role: "switch",
                        "aria-label": t("profile.alerts.toggleActiveAria", { route: routeTitle }),
                      }}
                    />
                  </Tooltip>
                  <Tooltip title={t("common.edit")}>
                    <IconButton
                      size="small"
                      aria-label={`${t("common.edit")} ${routeTitle}`}
                      onClick={() => openEditDialog(alert)}
                    >
                      <EditIcon fontSize="small" />
                    </IconButton>
                  </Tooltip>
                  <Tooltip title={t("common.delete")}>
                    <IconButton
                      size="small"
                      color="error"
                      aria-label={`${t("common.delete")} ${routeTitle}`}
                      onClick={() => setDeleteTarget(alert)}
                    >
                      <DeleteIcon fontSize="small" />
                    </IconButton>
                  </Tooltip>
                </Stack>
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
          <DialogTitle id="alert-dialog-title">
            {editingAlert ? t("profile.alerts.editTitle") : t("profile.alerts.addTitle")}
          </DialogTitle>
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
              <Typography variant="subtitle2" color="text.secondary">
                {t("ads.filter.preferencesTitle")}
              </Typography>
              <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
                <FormControl fullWidth size="small">
                  <InputLabel id="alert-luggage-label">
                    {t("ads.preferences.luggageLabel")}
                  </InputLabel>
                  <Controller
                    name="luggageSize"
                    control={control}
                    render={({ field }) => (
                      <Select
                        labelId="alert-luggage-label"
                        id="alert-luggage-select"
                        label={t("ads.preferences.luggageLabel")}
                        value={field.value ?? ""}
                        onChange={field.onChange}
                      >
                        <MenuItem value="">
                          <em>{t("ads.filter.anyOption")}</em>
                        </MenuItem>
                        <MenuItem value="None">{t("ads.preferences.luggageNone")}</MenuItem>
                        <MenuItem value="Small">{t("ads.preferences.luggageSmall")}</MenuItem>
                        <MenuItem value="Medium">{t("ads.preferences.luggageMedium")}</MenuItem>
                        <MenuItem value="Large">{t("ads.preferences.luggageLarge")}</MenuItem>
                      </Select>
                    )}
                  />
                </FormControl>
                <FormControl fullWidth size="small">
                  <InputLabel id="alert-pets-label">{t("ads.preferences.petsLabel")}</InputLabel>
                  <Controller
                    name="petsAllowed"
                    control={control}
                    render={({ field }) => (
                      <Select
                        labelId="alert-pets-label"
                        id="alert-pets-select"
                        label={t("ads.preferences.petsLabel")}
                        value={field.value ?? ""}
                        onChange={field.onChange}
                      >
                        <MenuItem value="">
                          <em>{t("ads.filter.anyOption")}</em>
                        </MenuItem>
                        <MenuItem value="true">{t("ads.preferences.petsAllowed")}</MenuItem>
                        <MenuItem value="false">{t("ads.preferences.petsNotAllowed")}</MenuItem>
                      </Select>
                    )}
                  />
                </FormControl>
              </Stack>
              <Stack direction={{ xs: "column", sm: "row" }} spacing={2}>
                <FormControl fullWidth size="small">
                  <InputLabel id="alert-smoking-label">
                    {t("ads.preferences.smokingLabel")}
                  </InputLabel>
                  <Controller
                    name="smokingAllowed"
                    control={control}
                    render={({ field }) => (
                      <Select
                        labelId="alert-smoking-label"
                        id="alert-smoking-select"
                        label={t("ads.preferences.smokingLabel")}
                        value={field.value ?? ""}
                        onChange={field.onChange}
                      >
                        <MenuItem value="">
                          <em>{t("ads.filter.anyOption")}</em>
                        </MenuItem>
                        <MenuItem value="false">{t("ads.preferences.smokingNotAllowed")}</MenuItem>
                        <MenuItem value="true">{t("ads.preferences.smokingAllowed")}</MenuItem>
                      </Select>
                    )}
                  />
                </FormControl>
                <FormControl fullWidth size="small">
                  <InputLabel id="alert-pickup-label">
                    {t("ads.preferences.pickupLabel")}
                  </InputLabel>
                  <Controller
                    name="flexiblePickup"
                    control={control}
                    render={({ field }) => (
                      <Select
                        labelId="alert-pickup-label"
                        id="alert-pickup-select"
                        label={t("ads.preferences.pickupLabel")}
                        value={field.value ?? ""}
                        onChange={field.onChange}
                      >
                        <MenuItem value="">
                          <em>{t("ads.filter.anyOption")}</em>
                        </MenuItem>
                        <MenuItem value="true">{t("ads.preferences.flexiblePickup")}</MenuItem>
                        <MenuItem value="false">{t("ads.preferences.fixedPickup")}</MenuItem>
                      </Select>
                    )}
                  />
                </FormControl>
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
        open={Boolean(matchesAlert)}
        onClose={() => {
          matchesControllerRef.current?.abort();
          setMatchesAlert(null);
        }}
        fullWidth
        maxWidth="sm"
        aria-labelledby="alert-matches-dialog-title"
      >
        <DialogTitle id="alert-matches-dialog-title">
          {matchesAlert
            ? t("profile.alerts.matchesDialogTitle", {
                route: formatAlertRoute(matchesAlert, t),
                count: matchesTotalCount,
              })
            : ""}
        </DialogTitle>
        <DialogContent dividers>
          {matchesLoading ? (
            <Stack spacing={1.5}>
              <Skeleton variant="rounded" height={56} />
              <Skeleton variant="rounded" height={56} />
            </Stack>
          ) : matchesError ? (
            <Alert severity="error">{matchesError}</Alert>
          ) : matchesItems.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              {t("profile.alerts.matchesEmpty")}
            </Typography>
          ) : (
            <List disablePadding>
              {matchesItems.map((item) => {
                const detailPath = item.isTransportNeed
                  ? `/transportneeds/${item.id}`
                  : `/transportoffers/${item.id}`;
                const seatsCount = item.isTransportNeed
                  ? (item.personSeatCount ?? 1)
                  : (item.remainingSeatCount ?? item.personSeatCount ?? 1);
                return (
                  <ResponsiveActionListItem
                    key={item.id}
                    sx={{ px: { xs: 0, sm: 1 } }}
                    action={
                      <Button
                        size="small"
                        variant="outlined"
                        component={RouterLink}
                        to={detailPath}
                        onClick={() => setMatchesAlert(null)}
                      >
                        {t("common.view")}
                      </Button>
                    }
                  >
                    <ListItemText
                      sx={{ my: 0 }}
                      primary={
                        <Stack
                          direction="row"
                          spacing={1}
                          alignItems="center"
                          flexWrap="wrap"
                          useFlexGap
                        >
                          <Typography variant="body2" fontWeight={600}>
                            {item.startLocationCity} → {item.destinationLocationCity}
                          </Typography>
                          <Chip
                            size="small"
                            variant="outlined"
                            label={
                              item.isTransportNeed
                                ? t("profile.alerts.adTypeNeed")
                                : t("profile.alerts.adTypeOffer")
                            }
                          />
                        </Stack>
                      }
                      secondary={`${item.startAt ? ToTextHelper.dateToText(item.startAt, lang) : ""} · ${item.price ?? 0} € · ${seatsCount} ${t("common.seat", { count: seatsCount })}`}
                    />
                  </ResponsiveActionListItem>
                );
              })}
            </List>
          )}
        </DialogContent>
        <DialogActions>
          <Button
            onClick={() => {
              matchesControllerRef.current?.abort();
              setMatchesAlert(null);
            }}
          >
            {t("common.close")}
          </Button>
        </DialogActions>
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
