import DevicesIcon from "@mui/icons-material/DevicesOutlined";
import LogoutIcon from "@mui/icons-material/LogoutOutlined";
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
  List,
  ListItem,
  ListItemIcon,
  ListItemText,
  Pagination,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import type { SessionModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { AccountService } from "../../services/AccountService";
import Errors from "../Errors";

const PAGE_SIZE = 20;

const ActiveSessionsSection = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [sessions, setSessions] = useState<SessionModel[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [revokeTarget, setRevokeTarget] = useState<SessionModel | null>(null);
  const [logoutOthersOpen, setLogoutOthersOpen] = useState(false);
  const [revoking, setRevoking] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);

  const loadSessions = useCallback(async () => {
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
    const res = await AccountService.getSessions(token, page, PAGE_SIZE, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }

    if (res.ok && res.data) {
      setSessions(res.data.items);
      setTotalPages(Math.max(1, res.data.totalPages || 1));
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [hasToken, page]);

  useEffect(() => {
    void loadSessions();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadSessions, connectivityRetryTick]);

  const handleConfirmRevoke = async () => {
    if (!auth.token || !revokeTarget?.id) {
      return;
    }
    setRevoking(true);
    setFeedback(null);
    setActionErrors([]);

    const res = await AccountService.revokeSession(revokeTarget.id, auth.token);
    setRevoking(false);
    setRevokeTarget(null);

    if (res.ok) {
      setFeedback(t("profile.sessions.revokeSuccess"));
      if (sessions.length === 1 && page > 1) {
        setPage((prev) => Math.max(1, prev - 1));
      } else {
        await loadSessions();
      }
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0
          ? res.messages
          : [t("profile.sessions.revokeFailed")]
      );
    }
  };

  const handleConfirmLogoutOthers = async () => {
    if (!auth.token) {
      return;
    }
    setRevoking(true);
    setFeedback(null);
    setActionErrors([]);

    const res = await AccountService.revokeOtherSessions(auth.token);
    setRevoking(false);
    setLogoutOthersOpen(false);

    if (res.ok) {
      setFeedback(t("profile.sessions.revokeOthersSuccess"));
      if (page !== 1) {
        setPage(1);
      } else {
        await loadSessions();
      }
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0
          ? res.messages
          : [t("profile.sessions.revokeFailed")]
      );
    }
  };

  const hasOtherSessions = sessions.some((s) => !s.isCurrent);

  return (
    <Box>
      <Stack
        direction={{ xs: "column", sm: "row" }}
        justifyContent="space-between"
        alignItems={{ xs: "flex-start", sm: "center" }}
        spacing={1.5}
        sx={{ mb: 2 }}
      >
        <Box>
          <Typography variant="h6" component="h2">
            {t("profile.sessions.title")}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {t("profile.sessions.subtitle")}
          </Typography>
        </Box>
        {hasOtherSessions ? (
          <Button
            variant="outlined"
            color="warning"
            size="small"
            startIcon={<LogoutIcon fontSize="small" />}
            onClick={() => setLogoutOthersOpen(true)}
            disabled={revoking}
          >
            {t("profile.sessions.logoutOthersButton")}
          </Button>
        ) : null}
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
              <Button color="inherit" size="small" onClick={() => void loadSessions()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.sessions.loadFailed")}
          </Alert>
        )
      ) : sessions.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 1 }}>
          {t("profile.sessions.empty")}
        </Typography>
      ) : (
        <>
          <List disablePadding>
            {sessions.map((session) => {
              const deviceName = session.deviceName || t("profile.sessions.unknownDevice");
              const lastActiveText = session.createdAt
                ? ToTextHelper.dateToText(session.createdAt, lang)
                : "";
              const expiresText = session.expiresAt
                ? ToTextHelper.dateToText(session.expiresAt, lang)
                : "";
              return (
                <ListItem
                  key={session.id ?? `${deviceName}-${session.createdAt}`}
                  divider
                  secondaryAction={
                    !session.isCurrent ? (
                      <Button
                        size="small"
                        variant="outlined"
                        color="error"
                        onClick={() => setRevokeTarget(session)}
                        disabled={revoking}
                      >
                        {t("profile.sessions.revokeButton")}
                      </Button>
                    ) : null
                  }
                >
                  <ListItemIcon sx={{ minWidth: 40 }}>
                    <DevicesIcon color={session.isCurrent ? "primary" : "action"} />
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
                          {deviceName}
                        </Typography>
                        {session.isCurrent ? (
                          <Chip
                            label={t("profile.sessions.currentDevice")}
                            color="primary"
                            size="small"
                            variant="outlined"
                          />
                        ) : null}
                      </Stack>
                    }
                    secondary={
                      [
                        lastActiveText
                          ? t("profile.sessions.lastActive", { date: lastActiveText })
                          : null,
                        expiresText ? t("profile.sessions.expiresOn", { date: expiresText }) : null,
                      ]
                        .filter(Boolean)
                        .join(" · ") || undefined
                    }
                  />
                </ListItem>
              );
            })}
          </List>

          {totalPages > 1 ? (
            <Box sx={{ display: "flex", justifyContent: "center", mt: 2 }}>
              <Pagination
                count={totalPages}
                page={page}
                onChange={(_e, nextPage) => setPage(nextPage)}
                color="primary"
              />
            </Box>
          ) : null}
        </>
      )}

      <Dialog
        open={Boolean(revokeTarget)}
        onClose={() => (revoking ? undefined : setRevokeTarget(null))}
        aria-labelledby="revoke-session-dialog-title"
      >
        <DialogTitle id="revoke-session-dialog-title">
          {t("profile.sessions.revokeDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>
            {t("profile.sessions.revokeDialogDescription", {
              device: revokeTarget?.deviceName || t("profile.sessions.unknownDevice"),
            })}
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setRevokeTarget(null)} disabled={revoking}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmRevoke()}
            color="error"
            variant="contained"
            disabled={revoking}
            startIcon={revoking ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("profile.sessions.revokeButton")}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog
        open={logoutOthersOpen}
        onClose={() => (revoking ? undefined : setLogoutOthersOpen(false))}
        aria-labelledby="logout-other-devices-dialog-title"
      >
        <DialogTitle id="logout-other-devices-dialog-title">
          {t("profile.sessions.logoutOthersDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>
            {t("profile.sessions.logoutOthersDialogDescription")}
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setLogoutOthersOpen(false)} disabled={revoking}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmLogoutOthers()}
            color="warning"
            variant="contained"
            disabled={revoking}
            startIcon={revoking ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("profile.sessions.logoutOthersButton")}
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  );
};

export default ActiveSessionsSection;
