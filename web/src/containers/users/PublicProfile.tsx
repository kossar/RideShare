import ArrowBackIcon from "@mui/icons-material/ArrowBack";
import CalendarIcon from "@mui/icons-material/CalendarMonth";
import CancelIcon from "@mui/icons-material/EventBusyOutlined";
import FlagIcon from "@mui/icons-material/FlagOutlined";
import RidesIcon from "@mui/icons-material/DirectionsCar";
import ScheduleIcon from "@mui/icons-material/ScheduleRounded";
import StarIcon from "@mui/icons-material/StarRounded";
import VerifiedUserIcon from "@mui/icons-material/VerifiedUserOutlined";
import {
  Alert,
  Avatar,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Container,
  Divider,
  Grid,
  Pagination,
  Rating,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate, useParams } from "react-router-dom";
import type { PublicUserProfileModel } from "../../api/types";
import ReportDialog from "../../components/moderation/ReportDialog";
import RatingBadge from "../../components/reviews/RatingBadge";
import {
  formatCompletionRate,
  formatResponseSpeedValue,
} from "../../components/reviews/ReliabilityBadges";
import VerifiedEmailBadge from "../../components/reviews/VerifiedEmailBadge";
import { AppContext } from "../../context/AppContext";
import { getUserIdFromToken } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { UserService } from "../../services/UserService";

const REVIEWS_PAGE_SIZE = 10;

const PublicProfile = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const { auth, connectivityRetryTick = 0 } = useContext(AppContext);

  const [profile, setProfile] = useState<PublicUserProfileModel | null>(null);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(true);
  const [notFound, setNotFound] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reportReviewId, setReportReviewId] = useState<string | null>(null);
  const [reportSuccess, setReportSuccess] = useState(false);
  const controllerRef = useRef<AbortController | null>(null);
  const currentUserId = getUserIdFromToken(auth.token);

  useEffect(() => {
    setPage(1);
  }, [id]);

  const loadProfile = useCallback(async () => {
    if (!id || !auth.token) {
      setLoading(false);
      return;
    }

    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setNotFound(false);
    setLoadError(null);

    const res = await UserService.getPublicProfile(
      id,
      auth.token,
      page,
      REVIEWS_PAGE_SIZE,
      controller.signal
    );

    if (controller.signal.aborted || res.aborted) {
      return;
    }

    if (res.ok && res.data) {
      setProfile(res.data);
    } else if (res.statusCode === 404) {
      setProfile(null);
      setNotFound(true);
    } else {
      setProfile(null);
      setLoadError(res.messages?.filter(Boolean).join(" ") || "");
    }

    setLoading(false);
  }, [auth.token, id, page]);

  useEffect(() => {
    void loadProfile();
    return () => {
      controllerRef.current?.abort();
    };
  }, [loadProfile, connectivityRetryTick]);

  const handleBack = () => {
    if (window.history.length > 1) {
      navigate(-1);
    } else {
      navigate("/");
    }
  };

  const reviews = profile?.recentReviews?.items ?? [];
  const totalPages = profile?.recentReviews?.totalPages ?? 0;
  const totalReviews = profile?.reviewCount ?? profile?.recentReviews?.totalCount ?? 0;
  const displayInitial = profile?.firstName?.trim().charAt(0).toUpperCase() || "?";

  return (
    <Container maxWidth="md" sx={{ my: 4 }}>
      <Box sx={{ mb: 2 }}>
        <Button variant="text" startIcon={<ArrowBackIcon />} onClick={handleBack}>
          {t("publicProfile.back")}
        </Button>
      </Box>

      {loading ? (
        <Card>
          <CardContent>
            <Stack spacing={2}>
              <Stack direction="row" spacing={2} alignItems="center">
                <Skeleton variant="circular" width={56} height={56} />
                <Box sx={{ flex: 1 }}>
                  <Skeleton variant="text" width="40%" height={36} />
                  <Skeleton variant="text" width="30%" height={24} />
                </Box>
              </Stack>
              <Skeleton variant="rectangular" height={84} />
              <Skeleton variant="rectangular" height={120} />
            </Stack>
          </CardContent>
        </Card>
      ) : notFound ? (
        <Alert severity="info">{t("publicProfile.notFound")}</Alert>
      ) : loadError !== null || !profile ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadProfile()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError || t("publicProfile.loadFailed")}
        </Alert>
      ) : (
        <Stack spacing={3}>
          <Card>
            <CardContent>
              <Stack
                direction={{ xs: "column", sm: "row" }}
                spacing={2}
                alignItems={{ xs: "flex-start", sm: "center" }}
                sx={{ mb: 3 }}
              >
                <Avatar
                  sx={{
                    width: 56,
                    height: 56,
                    bgcolor: "primary.main",
                    color: "primary.contrastText",
                    fontSize: "1.5rem",
                    fontWeight: 700,
                  }}
                >
                  {displayInitial}
                </Avatar>
                <Box>
                  <Typography variant="h4" component="h1" gutterBottom sx={{ mb: 0.5 }}>
                    {profile.firstName}
                  </Typography>
                  <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                    <RatingBadge
                      averageRating={profile.averageRating}
                      reviewCount={profile.reviewCount}
                      showNoReviews
                    />
                    <VerifiedEmailBadge verified={profile.emailConfirmed} />
                    {(profile.noShowCount ?? 0) > 0 ? (
                      <Chip
                        size="small"
                        color="error"
                        variant="outlined"
                        label={t("publicProfile.noShowsBadge", { count: profile.noShowCount })}
                      />
                    ) : null}
                  </Stack>
                </Box>
              </Stack>

              <Divider sx={{ mb: 2.5 }} />

              <Grid container spacing={2}>
                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <CalendarIcon color="action" />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("publicProfile.memberSince")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {profile.memberSince
                          ? ToTextHelper.dateOnlyToText(profile.memberSince, lang)
                          : "-"}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>

                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <RidesIcon color="action" />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("publicProfile.completedRides")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {profile.completedRidesCount ?? 0}
                      </Typography>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("reliability.roleSplitSummary", {
                          driver: profile.driverCompletedRidesCount ?? 0,
                          passenger: profile.passengerCompletedRidesCount ?? 0,
                        })}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>

                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <StarIcon sx={{ color: "warning.main" }} />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("publicProfile.reviewsCount")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {totalReviews}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>

                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <VerifiedUserIcon
                      color={
                        profile.reliableCompletionRatePercent != null &&
                        profile.reliableCompletionRatePercent >= 90
                          ? "success"
                          : "action"
                      }
                    />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("reliability.completionRateLabel")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {profile.reliableCompletionRatePercent != null
                          ? `${formatCompletionRate(profile.reliableCompletionRatePercent)}%`
                          : t("reliability.completionRateNew")}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>

                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <ScheduleIcon color="action" />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("reliability.responseTimeLabel")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {profile.medianResponseMinutes != null
                          ? formatResponseSpeedValue(profile.medianResponseMinutes, t)
                          : t("reliability.responseTimeNoData")}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>

                <Grid item xs={12} sm={4}>
                  <Stack direction="row" spacing={1.25} alignItems="center">
                    <CancelIcon
                      color={(profile.lateCancellationCount ?? 0) > 0 ? "error" : "action"}
                    />
                    <Box>
                      <Typography variant="caption" color="text.secondary" display="block">
                        {t("reliability.cancellations90dLabel")}
                      </Typography>
                      <Typography variant="body1" fontWeight={600}>
                        {(profile.lateCancellationCount ?? 0) > 0
                          ? t("reliability.cancellationsWithLate", {
                              total: profile.acceptedCancellationCount ?? 0,
                              late: profile.lateCancellationCount ?? 0,
                            })
                          : (profile.acceptedCancellationCount ?? 0)}
                      </Typography>
                    </Box>
                  </Stack>
                </Grid>
              </Grid>
            </CardContent>
          </Card>

          <Card>
            <CardContent>
              <Typography variant="h6" component="h2" gutterBottom>
                {t("publicProfile.reviewsTitle", { count: totalReviews })}
              </Typography>

              {reportSuccess ? (
                <Alert severity="success" onClose={() => setReportSuccess(false)} sx={{ mb: 2 }}>
                  {t("moderation.submitSuccess")}
                </Alert>
              ) : null}

              {reviews.length === 0 ? (
                <Typography variant="body2" color="text.secondary">
                  {t("publicProfile.noReviews")}
                </Typography>
              ) : (
                <Stack spacing={2}>
                  {reviews.map((review) => (
                    <Card key={review.id} variant="outlined">
                      <CardContent>
                        <Stack
                          direction={{ xs: "column", sm: "row" }}
                          justifyContent="space-between"
                          alignItems={{ xs: "flex-start", sm: "center" }}
                          spacing={1}
                          sx={{ mb: review.comment ? 1 : 0 }}
                        >
                          <Stack
                            direction="row"
                            spacing={1.5}
                            alignItems="center"
                            flexWrap="wrap"
                            useFlexGap
                          >
                            <Rating value={review.rating ?? 0} readOnly size="small" />
                            <Typography variant="subtitle2" fontWeight={600}>
                              {review.reviewerName || t("common.user")}
                            </Typography>
                            {review.revieweeRole ? (
                              <Chip
                                size="small"
                                variant="outlined"
                                label={
                                  review.revieweeRole === "Driver"
                                    ? t("reliability.roleDriver")
                                    : t("reliability.rolePassenger")
                                }
                              />
                            ) : null}
                            {review.originCity && review.destinationCity ? (
                              <Typography variant="caption" color="text.secondary">
                                {review.originCity} → {review.destinationCity}
                              </Typography>
                            ) : null}
                          </Stack>
                          <Stack direction="row" spacing={1} alignItems="center">
                            <Typography variant="caption" color="text.secondary">
                              {review.createdAt
                                ? ToTextHelper.dateToText(review.createdAt, lang)
                                : ""}
                            </Typography>
                            {auth.token && review.id && review.reviewerId !== currentUserId ? (
                              <Button
                                size="small"
                                color="error"
                                variant="text"
                                startIcon={<FlagIcon fontSize="small" />}
                                onClick={() => {
                                  setReportSuccess(false);
                                  setReportReviewId(review.id!);
                                }}
                              >
                                {t("moderation.reportReviewButton")}
                              </Button>
                            ) : null}
                          </Stack>
                        </Stack>
                        {review.comment ? (
                          <Typography variant="body2" sx={{ whiteSpace: "pre-line" }}>
                            {review.comment}
                          </Typography>
                        ) : null}
                      </CardContent>
                    </Card>
                  ))}

                  {totalPages > 1 ? (
                    <Box sx={{ display: "flex", justifyContent: "center", pt: 1 }}>
                      <Pagination
                        count={totalPages}
                        page={page}
                        onChange={(_e, nextPage) => setPage(nextPage)}
                        color="primary"
                        aria-label={t("publicProfile.paginationAria")}
                      />
                    </Box>
                  ) : null}
                </Stack>
              )}
            </CardContent>
          </Card>
        </Stack>
      )}
      {auth.token ? (
        <ReportDialog
          open={Boolean(reportReviewId)}
          targetReviewId={reportReviewId}
          jwt={auth.token}
          onClose={() => setReportReviewId(null)}
          onSubmitted={() => setReportSuccess(true)}
        />
      ) : null}
    </Container>
  );
};

export default PublicProfile;
