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
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  Container,
  Divider,
  Grid,
  Pagination,
  Skeleton,
  Stack,
  ToggleButton,
  ToggleButtonGroup,
  Typography,
} from "@mui/material";
import { useCallback, useContext, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate, useParams } from "react-router-dom";
import type { PublicUserProfileModel } from "../../api/types";
import ReportDialog from "../../components/moderation/ReportDialog";
import UserAvatar from "../../components/common/UserAvatar";
import TravelerVibeChips, { hasTravelerVibe } from "../../components/profile/TravelerVibeChips";
import CoTravelerBadge from "../../components/reviews/CoTravelerBadge";
import RatingBadge, { RoleRatingBadge } from "../../components/reviews/RatingBadge";
import ReviewCard from "../../components/reviews/ReviewCard";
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
type ProfileReviewRoleFilter = "all" | "Driver" | "Passenger";

const PublicProfile = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const { auth, connectivityRetryTick = 0 } = useContext(AppContext);

  const [profile, setProfile] = useState<PublicUserProfileModel | null>(null);
  const [page, setPage] = useState(1);
  const [roleFilter, setRoleFilter] = useState<ProfileReviewRoleFilter>("all");
  const [loading, setLoading] = useState(true);
  const [notFound, setNotFound] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reportReviewId, setReportReviewId] = useState<string | null>(null);
  const [reportSuccess, setReportSuccess] = useState(false);
  const controllerRef = useRef<AbortController | null>(null);
  const currentUserId = getUserIdFromToken(auth.token);

  useEffect(() => {
    setPage(1);
    setRoleFilter("all");
  }, [id]);

  const handleRoleFilterChange = (nextRole: ProfileReviewRoleFilter | null) => {
    if (!nextRole || nextRole === roleFilter) {
      return;
    }
    setRoleFilter(nextRole);
    setPage(1);
  };

  const loadProfile = useCallback(async () => {
    if (!id) {
      setLoading(false);
      setNotFound(true);
      return;
    }

    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setNotFound(false);
    setLoadError(null);

    const res =
      roleFilter === "all"
        ? await UserService.getPublicProfile(
            id,
            auth.token,
            page,
            REVIEWS_PAGE_SIZE,
            controller.signal
          )
        : await UserService.getPublicProfile(
            id,
            auth.token,
            page,
            REVIEWS_PAGE_SIZE,
            controller.signal,
            roleFilter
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
  }, [auth.token, id, page, roleFilter]);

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
  const driverReviewsCount = profile?.driverReviewCount ?? 0;
  const passengerReviewsCount = profile?.passengerReviewCount ?? 0;
  const displayedReviewsCount =
    roleFilter === "all"
      ? totalReviews
      : (profile?.recentReviews?.totalCount ??
        (roleFilter === "Driver" ? driverReviewsCount : passengerReviewsCount));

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
                <UserAvatar firstName={profile.firstName} avatarUrl={profile.avatarUrl} size={56} />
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
                    {currentUserId !== profile.id ? (
                      <CoTravelerBadge count={profile.priorCompletedRidesWithViewer} />
                    ) : null}
                    {(profile.noShowCount ?? 0) > 0 ? (
                      <Chip
                        size="small"
                        color="error"
                        variant="outlined"
                        label={t("publicProfile.noShowsBadge", { count: profile.noShowCount })}
                      />
                    ) : null}
                  </Stack>
                  <Stack
                    direction="row"
                    spacing={1}
                    alignItems="center"
                    flexWrap="wrap"
                    useFlexGap
                    sx={{ mt: 1 }}
                  >
                    <RoleRatingBadge
                      reviewRole="Driver"
                      overallReviewCount={profile.reviewCount}
                      driverAverageRating={profile.driverAverageRating}
                      driverReviewCount={profile.driverReviewCount}
                      alwaysShow
                    />
                    <RoleRatingBadge
                      reviewRole="Passenger"
                      overallReviewCount={profile.reviewCount}
                      passengerAverageRating={profile.passengerAverageRating}
                      passengerReviewCount={profile.passengerReviewCount}
                      alwaysShow
                    />
                  </Stack>
                </Box>
              </Stack>

              {profile.bio || hasTravelerVibe(profile) ? (
                <Box data-testid="public-profile-traveler-section" sx={{ mb: 2.5 }}>
                  <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 0.75 }}>
                    {t("publicProfile.aboutTitle")}
                  </Typography>
                  {profile.bio ? (
                    <Typography
                      variant="body1"
                      sx={{
                        whiteSpace: "pre-line",
                        mb: hasTravelerVibe(profile) ? 1.25 : 0,
                      }}
                    >
                      {profile.bio}
                    </Typography>
                  ) : null}
                  <TravelerVibeChips
                    chattiness={profile.chattiness}
                    musicPreference={profile.musicPreference}
                    spokenLanguages={profile.spokenLanguages}
                    size="small"
                  />
                </Box>
              ) : null}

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
              <Stack
                direction={{ xs: "column", sm: "row" }}
                justifyContent="space-between"
                alignItems={{ xs: "flex-start", sm: "center" }}
                spacing={1.5}
                sx={{ mb: 2 }}
              >
                <Typography variant="h6" component="h2">
                  {t("publicProfile.reviewsTitle", { count: displayedReviewsCount })}
                </Typography>

                <ToggleButtonGroup
                  size="small"
                  exclusive
                  value={roleFilter}
                  onChange={(_e, value: ProfileReviewRoleFilter | null) =>
                    handleRoleFilterChange(value)
                  }
                  aria-label={t("publicProfile.reviewRoleFilterAria")}
                  sx={{ flexWrap: "wrap" }}
                >
                  <ToggleButton value="all">
                    {t("publicProfile.filterAll", { count: totalReviews })}
                  </ToggleButton>
                  <ToggleButton value="Driver">
                    {t("publicProfile.filterDriver", { count: driverReviewsCount })}
                  </ToggleButton>
                  <ToggleButton value="Passenger">
                    {t("publicProfile.filterPassenger", { count: passengerReviewsCount })}
                  </ToggleButton>
                </ToggleButtonGroup>
              </Stack>

              {reportSuccess ? (
                <Alert severity="success" onClose={() => setReportSuccess(false)} sx={{ mb: 2 }}>
                  {t("moderation.submitSuccess")}
                </Alert>
              ) : null}

              {reviews.length === 0 ? (
                <Typography variant="body2" color="text.secondary">
                  {roleFilter === "all"
                    ? t("publicProfile.noReviews")
                    : t("publicProfile.noReviewsForRole")}
                </Typography>
              ) : (
                <Stack spacing={2}>
                  {reviews.map((review) => (
                    <ReviewCard
                      key={review.id}
                      review={review}
                      lang={lang}
                      action={
                        auth.token && review.id && review.reviewerId !== currentUserId ? (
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
                        ) : undefined
                      }
                    />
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
