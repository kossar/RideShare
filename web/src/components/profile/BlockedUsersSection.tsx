import BlockIcon from "@mui/icons-material/BlockOutlined";
import UnblockIcon from "@mui/icons-material/LockOpenOutlined";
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
import type { BlockedUserModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { AccountService } from "../../services/AccountService";
import Errors from "../Errors";

const PAGE_SIZE = 20;

function formatUserName(user: BlockedUserModel, fallback: string): string {
  const full = `${user.firstName ?? ""} ${user.lastName ?? ""}`.trim();
  return full || fallback;
}

const BlockedUsersSection = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth, serverUnreachable = false, connectivityRetryTick = 0 } = useContext(AppContext);

  const [blocks, setBlocks] = useState<BlockedUserModel[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [feedback, setFeedback] = useState<string | null>(null);
  const [actionErrors, setActionErrors] = useState<string[]>([]);

  const [unblockTarget, setUnblockTarget] = useState<BlockedUserModel | null>(null);
  const [unblocking, setUnblocking] = useState(false);

  const controllerRef = useRef<AbortController | null>(null);
  const tokenRef = useRef(auth.token);
  tokenRef.current = auth.token;
  const hasToken = Boolean(auth.token);
  const currentUserId = getUserIdFromToken(auth.token);

  const loadBlocks = useCallback(async () => {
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
    const res = await AccountService.getBlocks(token, page, PAGE_SIZE, controller.signal);
    if (controller.signal.aborted || res.aborted) {
      return;
    }
    if (res.ok && res.data) {
      setBlocks(res.data.items);
      setTotalPages(Math.max(1, res.data.totalPages || 1));
    } else {
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [currentUserId, hasToken, page]);

  useEffect(() => {
    void loadBlocks();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadBlocks, connectivityRetryTick]);

  const handleConfirmUnblock = async () => {
    const token = tokenRef.current;
    if (!token || !unblockTarget?.blockedUserId) return;
    setUnblocking(true);
    setFeedback(null);
    setActionErrors([]);
    const res = await AccountService.unblockUser(unblockTarget.blockedUserId, token);
    setUnblocking(false);
    setUnblockTarget(null);

    if (res.ok) {
      setFeedback(t("profile.blocks.unblockSuccess"));
      if (blocks.length === 1 && page > 1) {
        setPage((prev) => Math.max(1, prev - 1));
      } else {
        await loadBlocks();
      }
    } else {
      setActionErrors(
        res.messages && res.messages.length > 0 ? res.messages : [t("profile.blocks.unblockFailed")]
      );
    }
  };

  return (
    <Box px={2} py={1}>
      <Box sx={{ mb: 2 }}>
        <Typography variant="h6" component="h2">
          {t("profile.blocks.title")}
        </Typography>
        <Typography variant="body2" color="text.secondary">
          {t("profile.blocks.subtitle")}
        </Typography>
      </Box>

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
              <Button color="inherit" size="small" onClick={() => void loadBlocks()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("profile.blocks.loadFailed")}
          </Alert>
        )
      ) : blocks.length === 0 ? (
        <Typography variant="body2" color="text.secondary" sx={{ py: 2 }}>
          {t("profile.blocks.empty")}
        </Typography>
      ) : (
        <>
          <List disablePadding>
            {blocks.map((block) => {
              const name = formatUserName(block, t("common.user"));
              const blockedDate = block.createdAt
                ? ToTextHelper.dateToText(block.createdAt, lang)
                : "";
              return (
                <ListItem
                  key={block.id ?? block.blockedUserId}
                  divider
                  secondaryAction={
                    <Button
                      size="small"
                      variant="outlined"
                      startIcon={<UnblockIcon fontSize="small" />}
                      onClick={() => setUnblockTarget(block)}
                      disabled={unblocking}
                    >
                      {t("profile.blocks.unblockButton")}
                    </Button>
                  }
                >
                  <ListItemIcon sx={{ minWidth: 40 }}>
                    <BlockIcon color="error" />
                  </ListItemIcon>
                  <ListItemText
                    primary={
                      <Typography variant="body1" fontWeight={600}>
                        {name}
                      </Typography>
                    }
                    secondary={
                      blockedDate ? t("profile.blocks.blockedOn", { date: blockedDate }) : undefined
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
        open={Boolean(unblockTarget)}
        onClose={() => (unblocking ? undefined : setUnblockTarget(null))}
        aria-labelledby="unblock-user-dialog-title"
      >
        <DialogTitle id="unblock-user-dialog-title">
          {t("profile.blocks.unblockDialogTitle")}
        </DialogTitle>
        <DialogContent>
          <DialogContentText>
            {t("profile.blocks.unblockDialogDescription", {
              name: unblockTarget ? formatUserName(unblockTarget, t("common.user")) : "",
            })}
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setUnblockTarget(null)} disabled={unblocking}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmUnblock()}
            variant="contained"
            disabled={unblocking}
            startIcon={unblocking ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("profile.blocks.unblockButton")}
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  );
};

export default BlockedUsersSection;
