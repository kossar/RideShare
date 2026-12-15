import { zodResolver } from "@hookform/resolvers/zod";
import AccessAlarmIcon from "@mui/icons-material/AccessAlarmOutlined";
import AddIcon from "@mui/icons-material/AddOutlined";
import NotificationsIcon from "@mui/icons-material/NotificationsNoneOutlined";
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Divider,
  MenuItem,
  Paper,
  Skeleton,
  Stack,
  Switch,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { z } from "zod";
import type { NotificationPreferenceModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { NotificationService } from "../../services/NotificationService";
import Errors from "../Errors";

type ChannelKey = "emailEnabled" | "pushEnabled" | "inAppEnabled";

type NotificationPreferenceType = NonNullable<NotificationPreferenceModel["type"]>;

interface NormalizedPreference {
  type: NotificationPreferenceType;
  emailEnabled: boolean;
  pushEnabled: boolean;
  inAppEnabled: boolean;
}

const PRESET_MINUTES = [2880, 1440, 720, 180, 60, 30, 15] as const;
const MAX_REMINDER_COUNT = 10;
const MIN_LEAD_MINUTES = 1;
const MAX_LEAD_MINUTES = 10080;

const customReminderSchema = z
  .object({
    amount: z.number().int().positive(),
    unit: z.enum(["minutes", "hours", "days"]),
  })
  .refine(
    (data) => {
      const multiplier = data.unit === "days" ? 1440 : data.unit === "hours" ? 60 : 1;
      const total = data.amount * multiplier;
      return total >= MIN_LEAD_MINUTES && total <= MAX_LEAD_MINUTES;
    },
    { path: ["amount"] }
  );

type CustomReminderFormValues = z.infer<typeof customReminderSchema>;

function normalizePreferences(items: NotificationPreferenceModel[]): NormalizedPreference[] {
  return items
    .filter((item): item is NotificationPreferenceModel & { type: NotificationPreferenceType } =>
      Boolean(item.type)
    )
    .map((item) => ({
      type: item.type,
      emailEnabled: Boolean(item.emailEnabled),
      pushEnabled: Boolean(item.pushEnabled),
      inAppEnabled: Boolean(item.inAppEnabled),
    }));
}

function normalizeReminderMinutes(items: number[]): number[] {
  return Array.from(
    new Set(
      items.filter((m) => Number.isInteger(m) && m >= MIN_LEAD_MINUTES && m <= MAX_LEAD_MINUTES)
    )
  )
    .sort((a, b) => b - a)
    .slice(0, MAX_REMINDER_COUNT);
}

const NotificationPreferencesSection = () => {
  const { t } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [preferences, setPreferences] = useState<NormalizedPreference[]>([]);
  const [savedPreferences, setSavedPreferences] = useState<NormalizedPreference[]>([]);
  const [reminderMinutes, setReminderMinutes] = useState<number[] | undefined>(undefined);
  const [savedReminderMinutes, setSavedReminderMinutes] = useState<number[] | undefined>(undefined);
  const [reminderHintError, setReminderHintError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveSuccess, setSaveSuccess] = useState(false);
  const [saveErrors, setSaveErrors] = useState<string[]>([]);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);

  const {
    control,
    handleSubmit,
    reset: resetCustomForm,
    formState: { errors: customFormErrors },
  } = useForm<CustomReminderFormValues>({
    resolver: zodResolver(customReminderSchema),
    defaultValues: { amount: 2, unit: "hours" },
  });

  const loadPreferences = useCallback(async () => {
    const token = tokenRef.current;
    if (!hasToken || !token) {
      setLoading(false);
      return;
    }

    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setLoadError(null);

    const res = await NotificationService.getPreferences(token, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }

    if (res.ok && res.data) {
      const normalized = normalizePreferences(res.data.preferences ?? []);
      setPreferences(normalized);
      setSavedPreferences(normalized);
      if (Array.isArray(res.data.departureReminderMinutes)) {
        const normalizedReminders = normalizeReminderMinutes(res.data.departureReminderMinutes);
        setReminderMinutes(normalizedReminders);
        setSavedReminderMinutes(normalizedReminders);
      } else {
        setReminderMinutes(undefined);
        setSavedReminderMinutes(undefined);
      }
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [hasToken]);

  useEffect(() => {
    void loadPreferences();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadPreferences, connectivityRetryTick]);

  const remindersDirty = useMemo(() => {
    if (reminderMinutes === undefined && savedReminderMinutes === undefined) {
      return false;
    }
    const curr = reminderMinutes ?? [];
    const saved = savedReminderMinutes ?? [];
    if (curr.length !== saved.length) {
      return true;
    }
    return curr.some((val, idx) => val !== saved[idx]);
  }, [reminderMinutes, savedReminderMinutes]);

  const isDirty = useMemo(() => {
    if (remindersDirty) {
      return true;
    }
    if (preferences.length !== savedPreferences.length) {
      return true;
    }
    return preferences.some((pref, idx) => {
      const saved = savedPreferences[idx];
      return (
        !saved ||
        pref.type !== saved.type ||
        pref.emailEnabled !== saved.emailEnabled ||
        pref.pushEnabled !== saved.pushEnabled ||
        pref.inAppEnabled !== saved.inAppEnabled
      );
    });
  }, [preferences, remindersDirty, savedPreferences]);

  const handleToggle = (type: string, channel: ChannelKey) => {
    setSaveSuccess(false);
    setSaveErrors([]);
    setPreferences((prev) =>
      prev.map((item) => (item.type === type ? { ...item, [channel]: !item[channel] } : item))
    );
  };

  const addLeadMinutes = (minutes: number) => {
    setSaveSuccess(false);
    setSaveErrors([]);
    setReminderHintError(null);
    const current = reminderMinutes ?? [];
    if (current.includes(minutes)) {
      return;
    }
    if (current.length >= MAX_REMINDER_COUNT) {
      setReminderHintError(
        t("profile.notifications.remindersMaxReached", { max: MAX_REMINDER_COUNT })
      );
      return;
    }
    setReminderMinutes(normalizeReminderMinutes([...current, minutes]));
  };

  const removeLeadMinutes = (minutes: number) => {
    setSaveSuccess(false);
    setSaveErrors([]);
    setReminderHintError(null);
    setReminderMinutes((prev) => (prev ?? []).filter((m) => m !== minutes));
  };

  const onAddCustomReminder = (values: CustomReminderFormValues) => {
    const multiplier = values.unit === "days" ? 1440 : values.unit === "hours" ? 60 : 1;
    const totalMinutes = values.amount * multiplier;
    if ((reminderMinutes ?? []).includes(totalMinutes)) {
      setReminderHintError(t("profile.notifications.remindersDuplicate"));
      return;
    }
    addLeadMinutes(totalMinutes);
    resetCustomForm({ amount: values.amount, unit: values.unit });
  };

  const handleSave = async () => {
    const token = tokenRef.current;
    if (!token || preferences.length === 0) {
      return;
    }

    setSaving(true);
    setSaveSuccess(false);
    setSaveErrors([]);

    const payload =
      remindersDirty && reminderMinutes !== undefined
        ? { preferences, departureReminderMinutes: reminderMinutes }
        : { preferences };

    const res = await NotificationService.updatePreferences(payload, token);
    setSaving(false);

    if (res.ok && res.data) {
      const normalized = normalizePreferences(res.data.preferences ?? []);
      setPreferences(normalized);
      setSavedPreferences(normalized);
      if (Array.isArray(res.data.departureReminderMinutes)) {
        const normalizedReminders = normalizeReminderMinutes(res.data.departureReminderMinutes);
        setReminderMinutes(normalizedReminders);
        setSavedReminderMinutes(normalizedReminders);
      }
      setSaveSuccess(true);
    } else {
      setSaveErrors(
        res.messages && res.messages.length > 0
          ? res.messages
          : [t("profile.notifications.saveFailed")]
      );
    }
  };

  const getTypeLabel = (type: string) =>
    t(`profile.notifications.types.${type}`, { defaultValue: type });

  const formatLeadLabel = (minutes: number): string => {
    if (minutes >= 2880 && minutes % 1440 === 0) {
      return t("profile.notifications.leadDays", { count: minutes / 1440 });
    }
    if (minutes % 60 === 0) {
      return t("profile.notifications.leadHours", { count: minutes / 60 });
    }
    return t("profile.notifications.leadMinutes", { count: minutes });
  };

  return (
    <Box>
      <Stack direction="row" spacing={1} alignItems="center" sx={{ mb: 0.5 }}>
        <NotificationsIcon color="action" fontSize="small" />
        <Typography variant="h6" component="h2">
          {t("profile.notifications.title")}
        </Typography>
      </Stack>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
        {t("profile.notifications.subtitle")}
      </Typography>

      {saveSuccess ? (
        <Alert severity="success" onClose={() => setSaveSuccess(false)} sx={{ mb: 2 }}>
          {t("profile.notifications.saveSuccess")}
        </Alert>
      ) : null}

      {saveErrors.length > 0 ? <Errors messages={saveErrors} /> : null}

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rounded" height={48} />
          <Skeleton variant="rounded" height={48} />
          <Skeleton variant="rounded" height={48} />
        </Stack>
      ) : loadError !== null ? (
        serverUnreachable ? null : (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void loadPreferences()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.notifications.loadFailed")}
          </Alert>
        )
      ) : preferences.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 1 }}>
          {t("profile.notifications.empty")}
        </Typography>
      ) : (
        <>
          <TableContainer component={Paper} variant="outlined" sx={{ mb: 2 }}>
            <Table size="small" aria-label={t("profile.notifications.title")}>
              <TableHead>
                <TableRow>
                  <TableCell>{t("profile.notifications.columnType")}</TableCell>
                  <TableCell align="center">{t("profile.notifications.channelEmail")}</TableCell>
                  <TableCell align="center">{t("profile.notifications.channelPush")}</TableCell>
                  <TableCell align="center">{t("profile.notifications.channelInApp")}</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {preferences.map((pref) => {
                  const typeLabel = getTypeLabel(pref.type);
                  return (
                    <TableRow key={pref.type} hover>
                      <TableCell component="th" scope="row">
                        <Typography variant="body2" fontWeight={500}>
                          {typeLabel}
                        </Typography>
                      </TableCell>
                      <TableCell align="center">
                        <Switch
                          size="small"
                          checked={pref.emailEnabled}
                          disabled={saving}
                          onChange={() => handleToggle(pref.type, "emailEnabled")}
                          inputProps={{
                            role: "switch",
                            "aria-label": t("profile.notifications.channelSwitchAria", {
                              channel: t("profile.notifications.channelEmail"),
                              type: typeLabel,
                            }),
                          }}
                        />
                      </TableCell>
                      <TableCell align="center">
                        <Switch
                          size="small"
                          checked={pref.pushEnabled}
                          disabled={saving}
                          onChange={() => handleToggle(pref.type, "pushEnabled")}
                          inputProps={{
                            role: "switch",
                            "aria-label": t("profile.notifications.channelSwitchAria", {
                              channel: t("profile.notifications.channelPush"),
                              type: typeLabel,
                            }),
                          }}
                        />
                      </TableCell>
                      <TableCell align="center">
                        <Switch
                          size="small"
                          checked={pref.inAppEnabled}
                          disabled={saving}
                          onChange={() => handleToggle(pref.type, "inAppEnabled")}
                          inputProps={{
                            role: "switch",
                            "aria-label": t("profile.notifications.channelSwitchAria", {
                              channel: t("profile.notifications.channelInApp"),
                              type: typeLabel,
                            }),
                          }}
                        />
                      </TableCell>
                    </TableRow>
                  );
                })}
              </TableBody>
            </Table>
          </TableContainer>

          {reminderMinutes !== undefined ? (
            <Paper variant="outlined" sx={{ p: 2, mb: 2 }}>
              <Stack direction="row" spacing={1} alignItems="center" sx={{ mb: 0.5 }}>
                <AccessAlarmIcon color="action" fontSize="small" />
                <Typography variant="subtitle2" component="h3">
                  {t("profile.notifications.remindersTitle")}
                </Typography>
              </Stack>
              <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
                {t("profile.notifications.remindersSubtitle")}
              </Typography>

              {reminderMinutes.length === 0 ? (
                <Alert severity="info" sx={{ mb: 1.5 }}>
                  {t("profile.notifications.remindersEmpty")}
                </Alert>
              ) : (
                <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap sx={{ mb: 1.5 }}>
                  {reminderMinutes.map((minutes) => (
                    <Chip
                      key={minutes}
                      label={formatLeadLabel(minutes)}
                      color="primary"
                      variant="outlined"
                      onDelete={saving ? undefined : () => removeLeadMinutes(minutes)}
                      disabled={saving}
                    />
                  ))}
                </Stack>
              )}

              <Typography
                variant="caption"
                color="text.secondary"
                display="block"
                sx={{ mb: 0.75 }}
              >
                {t("profile.notifications.remindersPresetsLabel")}
              </Typography>
              <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap sx={{ mb: 1.5 }}>
                {PRESET_MINUTES.map((preset) => {
                  const isActive = reminderMinutes.includes(preset);
                  return (
                    <Chip
                      key={preset}
                      size="small"
                      label={formatLeadLabel(preset)}
                      variant={isActive ? "filled" : "outlined"}
                      color={isActive ? "primary" : "default"}
                      disabled={saving}
                      onClick={() =>
                        isActive ? removeLeadMinutes(preset) : addLeadMinutes(preset)
                      }
                    />
                  );
                })}
              </Stack>

              <Divider sx={{ my: 1.5 }} />

              <Box
                component="form"
                onSubmit={(e) => {
                  e.preventDefault();
                  void handleSubmit(onAddCustomReminder)(e);
                }}
                noValidate
              >
                <Stack
                  direction={{ xs: "column", sm: "row" }}
                  spacing={1}
                  alignItems={{ xs: "stretch", sm: "flex-start" }}
                >
                  <Controller
                    name="amount"
                    control={control}
                    render={({ field }) => (
                      <TextField
                        {...field}
                        onChange={(e) => {
                          const parsed = Number.parseInt(e.target.value, 10);
                          field.onChange(Number.isNaN(parsed) ? 0 : parsed);
                        }}
                        size="small"
                        type="number"
                        label={t("profile.notifications.remindersCustomAmount")}
                        error={Boolean(customFormErrors.amount)}
                        helperText={
                          customFormErrors.amount
                            ? t("profile.notifications.remindersCustomInvalid")
                            : undefined
                        }
                        inputProps={{ min: 1, max: 10080 }}
                        sx={{ width: { xs: "100%", sm: 140 } }}
                        disabled={saving}
                      />
                    )}
                  />
                  <Controller
                    name="unit"
                    control={control}
                    render={({ field }) => (
                      <TextField
                        {...field}
                        select
                        size="small"
                        label={t("profile.notifications.remindersCustomUnit")}
                        sx={{ width: { xs: "100%", sm: 140 } }}
                        disabled={saving}
                      >
                        <MenuItem value="minutes">
                          {t("profile.notifications.unitMinutes")}
                        </MenuItem>
                        <MenuItem value="hours">{t("profile.notifications.unitHours")}</MenuItem>
                        <MenuItem value="days">{t("profile.notifications.unitDays")}</MenuItem>
                      </TextField>
                    )}
                  />
                  <Button
                    type="submit"
                    variant="outlined"
                    size="small"
                    startIcon={<AddIcon fontSize="small" />}
                    disabled={saving}
                    sx={{ height: 40 }}
                  >
                    {t("profile.notifications.remindersAddButton")}
                  </Button>
                </Stack>
              </Box>

              {reminderHintError ? (
                <Alert
                  severity="warning"
                  onClose={() => setReminderHintError(null)}
                  sx={{ mt: 1.5 }}
                >
                  {reminderHintError}
                </Alert>
              ) : null}
            </Paper>
          ) : null}

          <Button
            variant="contained"
            onClick={() => void handleSave()}
            disabled={!isDirty || saving}
            startIcon={saving ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("profile.notifications.saveButton")}
          </Button>
        </>
      )}
    </Box>
  );
};

export default NotificationPreferencesSection;
