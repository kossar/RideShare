import { NotificationsNoneOutlined as NotificationsIcon } from "@mui/icons-material";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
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
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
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

const NotificationPreferencesSection = () => {
  const { t } = useTranslation();
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [preferences, setPreferences] = useState<NormalizedPreference[]>([]);
  const [savedPreferences, setSavedPreferences] = useState<NormalizedPreference[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveSuccess, setSaveSuccess] = useState(false);
  const [saveErrors, setSaveErrors] = useState<string[]>([]);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);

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

  const isDirty = useMemo(() => {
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
  }, [preferences, savedPreferences]);

  const handleToggle = (type: string, channel: ChannelKey) => {
    setSaveSuccess(false);
    setSaveErrors([]);
    setPreferences((prev) =>
      prev.map((item) => (item.type === type ? { ...item, [channel]: !item[channel] } : item))
    );
  };

  const handleSave = async () => {
    const token = tokenRef.current;
    if (!token || preferences.length === 0) {
      return;
    }

    setSaving(true);
    setSaveSuccess(false);
    setSaveErrors([]);

    const res = await NotificationService.updatePreferences({ preferences }, token);
    setSaving(false);

    if (res.ok && res.data) {
      const normalized = normalizePreferences(res.data.preferences ?? []);
      setPreferences(normalized);
      setSavedPreferences(normalized);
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
