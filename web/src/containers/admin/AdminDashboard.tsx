import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Container,
  Pagination,
  Paper,
  Skeleton,
  Stack,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tabs,
  TextField,
  Typography,
} from "@mui/material";
import { FormEvent, useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { AdminUserModel, FaqItemModel, ReportCategory, ReportModel } from "../../api/types";
import { AppContext } from "../../context/AppContext";
import { isAdminToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { ModerationService } from "../../services/ModerationService";
import { REPORT_CATEGORIES } from "../../validation/schemas";

const AdminDashboard = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { auth } = useContext(AppContext);
  const jwt = auth.token ?? "";
  const isAdmin = isAdminToken(auth.token);

  const [tab, setTab] = useState(0);
  const [feedback, setFeedback] = useState<{ type: "success" | "error"; text: string } | null>(
    null
  );

  // Reports tab
  const [reportFilter, setReportFilter] = useState<string>("Open");
  const [reportCategoryFilter, setReportCategoryFilter] = useState<string>("All");
  const [reports, setReports] = useState<ReportModel[]>([]);
  const [reportsPage, setReportsPage] = useState(1);
  const [reportsTotalPages, setReportsTotalPages] = useState(1);
  const [reportsLoading, setReportsLoading] = useState(false);

  // Users tab
  const [userSearch, setUserSearch] = useState("");
  const [submittedUserSearch, setSubmittedUserSearch] = useState("");
  const [users, setUsers] = useState<AdminUserModel[]>([]);
  const [usersPage, setUsersPage] = useState(1);
  const [usersTotalPages, setUsersTotalPages] = useState(1);
  const [usersLoading, setUsersLoading] = useState(false);

  // FAQ tab
  const [faqs, setFaqs] = useState<FaqItemModel[]>([]);
  const [faqsLoading, setFaqsLoading] = useState(false);
  const [editingFaqId, setEditingFaqId] = useState<string | null>(null);
  const [faqQuestion, setFaqQuestion] = useState("");
  const [faqAnswer, setFaqAnswer] = useState("");

  const [busyId, setBusyId] = useState<string | null>(null);
  const usersReqIdRef = useRef(0);

  const reportStatusLabel = (status?: string | null) => {
    switch (status) {
      case "Open":
        return t("admin.filterOpen");
      case "Resolved":
        return t("admin.filterResolved");
      case "Dismissed":
        return t("admin.filterDismissed");
      default:
        return status ?? "-";
    }
  };

  const reportCategoryInfo = (
    category?: ReportCategory | string | null
  ): {
    label: string;
    color: "default" | "error" | "warning" | "info";
  } => {
    switch (category) {
      case "Harassment":
        return { label: t("moderation.categories.Harassment"), color: "error" };
      case "UnsafeBehavior":
        return { label: t("moderation.categories.UnsafeBehavior"), color: "error" };
      case "SpamScam":
        return { label: t("moderation.categories.SpamScam"), color: "warning" };
      case "NoShow":
        return { label: t("moderation.categories.NoShow"), color: "info" };
      case "Other":
        return { label: t("moderation.categories.Other"), color: "default" };
      default:
        return { label: category ?? "-", color: "default" };
    }
  };

  const loadReports = useCallback(async () => {
    if (!jwt || !isAdmin) return;
    setReportsLoading(true);
    const res =
      reportCategoryFilter === "All"
        ? await ModerationService.getReports(jwt, reportFilter, reportsPage)
        : await ModerationService.getReports(
            jwt,
            reportFilter,
            reportsPage,
            50,
            reportCategoryFilter
          );
    if (res.ok && res.data) {
      const nextTotalPages = Math.max(1, res.data.totalPages ?? 1);
      setReportsTotalPages(nextTotalPages);
      if (reportsPage > nextTotalPages) {
        setReportsPage(nextTotalPages);
      } else {
        setReports(res.data.items ?? []);
      }
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
    setReportsLoading(false);
  }, [isAdmin, jwt, reportCategoryFilter, reportFilter, reportsPage, t]);

  const loadUsers = useCallback(async () => {
    if (!jwt || !isAdmin) return;
    const reqId = ++usersReqIdRef.current;
    setUsersLoading(true);
    const res = await ModerationService.getUsers(jwt, submittedUserSearch, usersPage);
    if (reqId !== usersReqIdRef.current) return;
    if (res.ok && res.data) {
      const nextTotalPages = Math.max(1, res.data.totalPages ?? 1);
      setUsersTotalPages(nextTotalPages);
      if (usersPage > nextTotalPages) {
        setUsersPage(nextTotalPages);
      } else {
        setUsers(res.data.items ?? []);
      }
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
    setUsersLoading(false);
  }, [isAdmin, jwt, submittedUserSearch, t, usersPage]);

  const loadFaqs = useCallback(async () => {
    setFaqsLoading(true);
    const res = await ModerationService.getFaqs();
    if (res.ok && res.data) {
      setFaqs(res.data);
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
    setFaqsLoading(false);
  }, [t]);

  useEffect(() => {
    if (!isAdmin) return;
    if (tab === 0) void loadReports();
    if (tab === 1) void loadUsers();
    if (tab === 2) void loadFaqs();
  }, [isAdmin, loadFaqs, loadReports, loadUsers, tab]);

  if (!isAdmin) {
    return (
      <Container maxWidth="md" sx={{ my: 6 }}>
        <Alert severity="error">{t("admin.accessDenied")}</Alert>
      </Container>
    );
  }

  const handleResolveReport = async (id: string, status: "Resolved" | "Dismissed") => {
    setBusyId(id);
    setFeedback(null);
    const res = await ModerationService.resolveReport(id, { status }, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      await loadReports();
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleHideAd = async (report: ReportModel) => {
    if (!report.targetAdId || !report.targetAdType) return;
    const adType = report.targetAdType === "Need" ? "Need" : "Offer";
    setBusyId(report.id ?? report.targetAdId);
    setFeedback(null);
    const res = await ModerationService.hideAd(adType, report.targetAdId, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleDeleteReview = async (report: ReportModel) => {
    if (!report.targetReviewId) return;
    setBusyId(report.id ?? report.targetReviewId);
    setFeedback(null);
    const res = await ModerationService.deleteReview(report.targetReviewId, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      await loadReports();
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleClearCooldown = async (userId: string) => {
    setBusyId(userId);
    setFeedback(null);
    const res = await ModerationService.clearNoShowCooldown(userId, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      await loadUsers();
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleToggleLock = async (userId: string, currentlyLocked: boolean) => {
    setBusyId(userId);
    setFeedback(null);
    const res = currentlyLocked
      ? await ModerationService.unlockUser(userId, jwt)
      : await ModerationService.lockUser(userId, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      if (tab === 1) {
        await loadUsers();
      }
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleSaveFaq = async (e: FormEvent) => {
    e.preventDefault();
    if (!faqQuestion.trim() || !faqAnswer.trim()) return;
    setBusyId("faq-form");
    setFeedback(null);

    const payload = { question: faqQuestion.trim(), answer: faqAnswer.trim() };
    const res = editingFaqId
      ? await ModerationService.updateFaq(editingFaqId, payload, jwt)
      : await ModerationService.createFaq(payload, jwt);
    setBusyId(null);

    if (res.ok) {
      setFaqQuestion("");
      setFaqAnswer("");
      setEditingFaqId(null);
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      await loadFaqs();
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  const handleDeleteFaq = async (id: string) => {
    setBusyId(id);
    setFeedback(null);
    const res = await ModerationService.deleteFaq(id, jwt);
    setBusyId(null);
    if (res.ok) {
      setFeedback({ type: "success", text: t("admin.actionSuccess") });
      await loadFaqs();
    } else {
      setFeedback({
        type: "error",
        text: res.messages?.filter(Boolean).join(" ") || t("admin.actionFailed"),
      });
    }
  };

  return (
    <Container maxWidth="lg" sx={{ my: 4 }}>
      <Typography variant="h4" component="h1" gutterBottom>
        {t("admin.title")}
      </Typography>

      {feedback ? (
        <Alert severity={feedback.type} onClose={() => setFeedback(null)} sx={{ mb: 2 }}>
          {feedback.text}
        </Alert>
      ) : null}

      <Paper variant="outlined" sx={{ mb: 3 }}>
        <Tabs value={tab} onChange={(_, next) => setTab(next)} aria-label={t("admin.title")}>
          <Tab label={t("admin.tabReports")} />
          <Tab label={t("admin.tabUsers")} />
          <Tab label={t("admin.tabFaq")} />
        </Tabs>
      </Paper>

      {tab === 0 ? (
        <Box>
          <Stack direction="row" spacing={1} sx={{ mb: 1.5 }} flexWrap="wrap" useFlexGap>
            {[
              { value: "Open", label: t("admin.filterOpen") },
              { value: "Resolved", label: t("admin.filterResolved") },
              { value: "Dismissed", label: t("admin.filterDismissed") },
              { value: "All", label: t("admin.filterAll") },
            ].map((opt) => (
              <Chip
                key={opt.value}
                label={opt.label}
                color={reportFilter === opt.value ? "primary" : "default"}
                variant={reportFilter === opt.value ? "filled" : "outlined"}
                onClick={() => {
                  setReportsPage(1);
                  setReportFilter(opt.value);
                }}
              />
            ))}
          </Stack>

          <Stack direction="row" spacing={1} sx={{ mb: 2 }} flexWrap="wrap" useFlexGap>
            {[
              { value: "All", label: t("admin.filterCategoryAll") },
              ...REPORT_CATEGORIES.map((category) => ({
                value: category,
                label: t(`moderation.categories.${category}`),
              })),
            ].map((opt) => (
              <Chip
                key={opt.value}
                size="small"
                label={opt.label}
                color={reportCategoryFilter === opt.value ? "secondary" : "default"}
                variant={reportCategoryFilter === opt.value ? "filled" : "outlined"}
                onClick={() => {
                  setReportsPage(1);
                  setReportCategoryFilter(opt.value);
                }}
              />
            ))}
          </Stack>

          {reportsLoading ? (
            <Stack spacing={1.5}>
              <Skeleton variant="rounded" height={64} />
              <Skeleton variant="rounded" height={64} />
            </Stack>
          ) : reports.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              {t("admin.noReports")}
            </Typography>
          ) : (
            <TableContainer component={Paper} variant="outlined">
              <Table size="small">
                <TableHead>
                  <TableRow>
                    <TableCell>{t("admin.reporter")}</TableCell>
                    <TableCell>{t("admin.targetUser")}</TableCell>
                    <TableCell>{t("admin.category")}</TableCell>
                    <TableCell>{t("admin.reason")}</TableCell>
                    <TableCell>{t("admin.status")}</TableCell>
                    <TableCell align="right">{t("admin.actions")}</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {reports.map((report) => {
                    const isBusy = busyId === report.id || busyId === report.targetUserId;
                    const adPath =
                      report.targetAdId && report.targetAdType
                        ? report.targetAdType === "Need"
                          ? `/transportneeds/${report.targetAdId}`
                          : `/transportoffers/${report.targetAdId}`
                        : null;
                    return (
                      <TableRow key={report.id}>
                        <TableCell>
                          <Typography variant="body2" fontWeight={600}>
                            {report.reporterName || t("common.user")}
                          </Typography>
                          {report.createdAt ? (
                            <Typography variant="caption" color="text.secondary">
                              {ToTextHelper.dateToText(report.createdAt, lang)}
                            </Typography>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          <Typography variant="body2">{report.targetUserName || "-"}</Typography>
                          {adPath ? (
                            <Button
                              component={RouterLink}
                              to={adPath}
                              size="small"
                              sx={{ p: 0, minWidth: 0, textTransform: "none" }}
                            >
                              {t("common.view")}
                            </Button>
                          ) : null}
                        </TableCell>
                        <TableCell>
                          {(() => {
                            const cat = reportCategoryInfo(report.category);
                            return (
                              <Chip
                                size="small"
                                label={cat.label}
                                color={cat.color}
                                variant={
                                  reportCategoryFilter === report.category ? "filled" : "outlined"
                                }
                                onClick={() => {
                                  if (!report.category) return;
                                  setReportsPage(1);
                                  setReportCategoryFilter((prev) =>
                                    prev === report.category ? "All" : report.category
                                  );
                                }}
                              />
                            );
                          })()}
                        </TableCell>
                        <TableCell sx={{ maxWidth: 320 }}>
                          <Stack spacing={0.5}>
                            <Typography
                              variant="body2"
                              sx={{ whiteSpace: "pre-wrap", wordBreak: "break-word" }}
                            >
                              {report.reason}
                            </Typography>
                            {report.isDisputed ? (
                              <Stack spacing={0.25}>
                                <Box>
                                  <Chip
                                    size="small"
                                    color="warning"
                                    label={t("admin.disputedBadge")}
                                  />
                                </Box>
                                {report.disputeReason ? (
                                  <Typography
                                    variant="caption"
                                    color="text.secondary"
                                    sx={{ whiteSpace: "pre-wrap", wordBreak: "break-word" }}
                                  >
                                    <strong>{t("admin.disputeReasonLabel")}</strong>{" "}
                                    {report.disputeReason}
                                  </Typography>
                                ) : null}
                              </Stack>
                            ) : null}
                            {report.targetReviewId ? (
                              <Box>
                                {report.targetReviewIsDeleted ? (
                                  <Chip
                                    size="small"
                                    variant="outlined"
                                    label={t("admin.reviewDeleted")}
                                  />
                                ) : (
                                  <Typography
                                    variant="caption"
                                    color="text.secondary"
                                    sx={{ whiteSpace: "pre-wrap", wordBreak: "break-word" }}
                                  >
                                    <strong>{t("admin.reportedReviewLabel")}</strong>{" "}
                                    {report.targetReviewRating != null
                                      ? `${report.targetReviewRating}★ `
                                      : ""}
                                    {report.targetReviewComment || ""}
                                  </Typography>
                                )}
                              </Box>
                            ) : null}
                          </Stack>
                        </TableCell>
                        <TableCell>
                          <Chip
                            size="small"
                            label={reportStatusLabel(report.status)}
                            color={
                              report.status === "Open"
                                ? "warning"
                                : report.status === "Resolved"
                                  ? "success"
                                  : "default"
                            }
                          />
                        </TableCell>
                        <TableCell align="right">
                          <Stack
                            direction="row"
                            spacing={1}
                            justifyContent="flex-end"
                            flexWrap="wrap"
                            useFlexGap
                          >
                            {report.targetAdId && report.targetAdType ? (
                              <Button
                                size="small"
                                variant="outlined"
                                color="warning"
                                disabled={isBusy}
                                onClick={() => void handleHideAd(report)}
                              >
                                {t("admin.hideAd")}
                              </Button>
                            ) : null}
                            {report.targetReviewId && !report.targetReviewIsDeleted ? (
                              <Button
                                size="small"
                                variant="outlined"
                                color="error"
                                disabled={isBusy}
                                onClick={() => void handleDeleteReview(report)}
                              >
                                {t("admin.deleteReview")}
                              </Button>
                            ) : null}
                            {report.targetUserId ? (
                              <Button
                                size="small"
                                variant="outlined"
                                color="error"
                                disabled={isBusy}
                                onClick={() => void handleToggleLock(report.targetUserId!, false)}
                              >
                                {t("admin.lockUser")}
                              </Button>
                            ) : null}
                            {report.status === "Open" && report.id ? (
                              <>
                                <Button
                                  size="small"
                                  variant="contained"
                                  color="success"
                                  disabled={isBusy}
                                  onClick={() => void handleResolveReport(report.id!, "Resolved")}
                                >
                                  {t("admin.resolve")}
                                </Button>
                                <Button
                                  size="small"
                                  variant="outlined"
                                  disabled={isBusy}
                                  onClick={() => void handleResolveReport(report.id!, "Dismissed")}
                                >
                                  {t("admin.dismiss")}
                                </Button>
                              </>
                            ) : null}
                          </Stack>
                        </TableCell>
                      </TableRow>
                    );
                  })}
                </TableBody>
              </Table>
            </TableContainer>
          )}
          {!reportsLoading && reportsTotalPages > 1 ? (
            <Box sx={{ display: "flex", justifyContent: "center", mt: 2 }}>
              <Pagination
                count={reportsTotalPages}
                page={reportsPage}
                onChange={(_e, nextPage) => setReportsPage(nextPage)}
                color="primary"
              />
            </Box>
          ) : null}
        </Box>
      ) : tab === 1 ? (
        <Box>
          <Stack
            component="form"
            direction="row"
            spacing={1.5}
            sx={{ mb: 2 }}
            onSubmit={(e) => {
              e.preventDefault();
              if (usersPage === 1 && submittedUserSearch === userSearch) {
                void loadUsers();
              } else {
                setUsersPage(1);
                setSubmittedUserSearch(userSearch);
              }
            }}
          >
            <TextField
              size="small"
              fullWidth
              placeholder={t("admin.userSearchPlaceholder")}
              value={userSearch}
              onChange={(e) => setUserSearch(e.target.value)}
            />
            <Button type="submit" variant="contained">
              {t("common.search")}
            </Button>
          </Stack>

          {usersLoading ? (
            <Stack spacing={1.5}>
              <Skeleton variant="rounded" height={56} />
              <Skeleton variant="rounded" height={56} />
            </Stack>
          ) : users.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              {t("admin.noUsers")}
            </Typography>
          ) : (
            <TableContainer component={Paper} variant="outlined">
              <Table size="small">
                <TableHead>
                  <TableRow>
                    <TableCell>{t("ads.detail.name")}</TableCell>
                    <TableCell>{t("auth.email")}</TableCell>
                    <TableCell>{t("admin.status")}</TableCell>
                    <TableCell align="right">{t("admin.actions")}</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {users.map((u) => (
                    <TableRow key={u.id}>
                      <TableCell>
                        <Stack
                          direction="row"
                          spacing={1}
                          alignItems="center"
                          flexWrap="wrap"
                          useFlexGap
                        >
                          <Typography variant="body2" fontWeight={600}>
                            {[u.firstName, u.lastName].filter(Boolean).join(" ")}
                          </Typography>
                          {u.isAdmin ? (
                            <Chip size="small" color="info" label={t("admin.roleAdmin")} />
                          ) : null}
                          {(u.noShowCount ?? 0) > 0 ? (
                            <Chip
                              size="small"
                              color="error"
                              variant="outlined"
                              label={t("publicProfile.noShowsBadge", { count: u.noShowCount })}
                            />
                          ) : null}
                          {u.noShowCooldownUntilUtc &&
                          new Date(u.noShowCooldownUntilUtc).getTime() > Date.now() ? (
                            <Chip
                              size="small"
                              color="warning"
                              variant="outlined"
                              label={t("admin.cooldownActive", {
                                date: ToTextHelper.dateToText(u.noShowCooldownUntilUtc, lang),
                              })}
                            />
                          ) : null}
                        </Stack>
                      </TableCell>
                      <TableCell>{u.email}</TableCell>
                      <TableCell>
                        <Chip
                          size="small"
                          color={u.isLockedOut ? "error" : "success"}
                          label={u.isLockedOut ? t("admin.statusLocked") : t("admin.statusActive")}
                        />
                      </TableCell>
                      <TableCell align="right">
                        <Stack direction="row" spacing={1} justifyContent="flex-end">
                          {u.id &&
                          u.noShowCooldownUntilUtc &&
                          new Date(u.noShowCooldownUntilUtc).getTime() > Date.now() ? (
                            <Button
                              size="small"
                              variant="outlined"
                              color="warning"
                              disabled={busyId === u.id}
                              onClick={() => void handleClearCooldown(u.id!)}
                            >
                              {t("admin.clearCooldown")}
                            </Button>
                          ) : null}
                          {!u.isAdmin && u.id ? (
                            <Button
                              size="small"
                              variant="outlined"
                              color={u.isLockedOut ? "success" : "error"}
                              disabled={busyId === u.id}
                              onClick={() => void handleToggleLock(u.id!, Boolean(u.isLockedOut))}
                            >
                              {u.isLockedOut ? t("admin.unlockUser") : t("admin.lockUser")}
                            </Button>
                          ) : null}
                        </Stack>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </TableContainer>
          )}
          {!usersLoading && usersTotalPages > 1 ? (
            <Box sx={{ display: "flex", justifyContent: "center", mt: 2 }}>
              <Pagination
                count={usersTotalPages}
                page={usersPage}
                onChange={(_e, nextPage) => setUsersPage(nextPage)}
                color="primary"
              />
            </Box>
          ) : null}
        </Box>
      ) : (
        <Stack spacing={3}>
          <Card variant="outlined">
            <CardContent>
              <Box component="form" onSubmit={handleSaveFaq}>
                <Stack spacing={2}>
                  <TextField
                    required
                    size="small"
                    label={t("admin.faqQuestion")}
                    value={faqQuestion}
                    onChange={(e) => setFaqQuestion(e.target.value)}
                    fullWidth
                  />
                  <TextField
                    required
                    size="small"
                    label={t("admin.faqAnswer")}
                    value={faqAnswer}
                    onChange={(e) => setFaqAnswer(e.target.value)}
                    multiline
                    rows={3}
                    fullWidth
                  />
                  <Stack direction="row" spacing={1}>
                    <Button
                      type="submit"
                      variant="contained"
                      disabled={busyId === "faq-form" || !faqQuestion.trim() || !faqAnswer.trim()}
                    >
                      {editingFaqId ? t("admin.faqUpdate") : t("admin.faqAdd")}
                    </Button>
                    {editingFaqId ? (
                      <Button
                        variant="outlined"
                        onClick={() => {
                          setEditingFaqId(null);
                          setFaqQuestion("");
                          setFaqAnswer("");
                        }}
                      >
                        {t("common.cancel")}
                      </Button>
                    ) : null}
                  </Stack>
                </Stack>
              </Box>
            </CardContent>
          </Card>

          {faqsLoading ? (
            <Skeleton variant="rounded" height={80} />
          ) : faqs.length === 0 ? (
            <Typography variant="body2" color="text.secondary">
              {t("admin.faqEmpty")}
            </Typography>
          ) : (
            <Stack spacing={1.5}>
              {faqs.map((faq) => (
                <Card key={faq.id} variant="outlined">
                  <CardContent>
                    <Typography variant="subtitle1" fontWeight={700}>
                      {faq.question}
                    </Typography>
                    <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5, mb: 1.5 }}>
                      {faq.answer}
                    </Typography>
                    <Stack direction="row" spacing={1}>
                      <Button
                        size="small"
                        variant="outlined"
                        onClick={() => {
                          setEditingFaqId(faq.id ?? null);
                          setFaqQuestion(faq.question ?? "");
                          setFaqAnswer(faq.answer ?? "");
                        }}
                      >
                        {t("common.edit")}
                      </Button>
                      {faq.id ? (
                        <Button
                          size="small"
                          variant="outlined"
                          color="error"
                          disabled={busyId === faq.id}
                          onClick={() => void handleDeleteFaq(faq.id!)}
                        >
                          {t("common.delete")}
                        </Button>
                      ) : null}
                    </Stack>
                  </CardContent>
                </Card>
              ))}
            </Stack>
          )}
        </Stack>
      )}
    </Container>
  );
};

export default AdminDashboard;
