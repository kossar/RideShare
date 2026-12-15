import {
  Alert,
  Box,
  Button,
  Collapse,
  Grid,
  Link,
  Paper,
  Skeleton,
  Stack,
  Typography,
} from "@mui/material";
import { useCallback, useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink } from "react-router-dom";
import type { PublicUserProfileModel } from "../../api/types";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { UserService } from "../../services/UserService";
import TravelerVibeChips, { hasTravelerVibe } from "../profile/TravelerVibeChips";
import ReviewCard from "../reviews/ReviewCard";

const PREVIEW_REVIEWS_PAGE_SIZE = 5;

export interface PosterTrustPreviewProps {
  userId: string;
  jwt?: string | null;
  expanded: boolean;
}

const PosterTrustPreview = ({ userId, jwt, expanded }: PosterTrustPreviewProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const [profile, setProfile] = useState<PublicUserProfileModel | null>(null);
  const [loading, setLoading] = useState(false);
  const [notFound, setNotFound] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);

  useEffect(() => {
    controllerRef.current?.abort();
    setProfile(null);
    setLoading(false);
    setNotFound(false);
    setLoadError(null);
  }, [userId, jwt]);

  const fetchPreview = useCallback(async () => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;

    setLoading(true);
    setNotFound(false);
    setLoadError(null);

    const res = await UserService.getPublicProfile(
      userId,
      jwt,
      1,
      PREVIEW_REVIEWS_PAGE_SIZE,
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
  }, [jwt, userId]);

  useEffect(() => {
    if (expanded && !profile && !loading && !notFound && loadError === null) {
      void fetchPreview();
    }
  }, [expanded, fetchPreview, loadError, loading, notFound, profile]);

  useEffect(() => {
    return () => {
      controllerRef.current?.abort();
    };
  }, []);

  const reviews = profile?.recentReviews?.items ?? [];
  const totalReviews = profile?.reviewCount ?? profile?.recentReviews?.totalCount ?? 0;

  return (
    <Collapse in={expanded} unmountOnExit>
      <Paper variant="outlined" sx={{ p: 2, mt: 1, borderRadius: 2 }}>
        {loading ? (
          <Stack spacing={1.5}>
            <Skeleton variant="rounded" height={52} />
            <Skeleton variant="rounded" height={72} />
          </Stack>
        ) : notFound ? (
          <Alert severity="info">{t("ads.detail.trustPreviewUnavailable")}</Alert>
        ) : loadError !== null || !profile ? (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void fetchPreview()}>
                {t("common.retry")}
              </Button>
            }
          >
            {loadError || t("ads.detail.trustPreviewLoadFailed")}
          </Alert>
        ) : (
          <Stack spacing={2}>
            <Grid container spacing={2}>
              <Grid item xs={12} sm={4}>
                <Typography variant="caption" color="text.secondary" display="block">
                  {t("publicProfile.completedRides")}
                </Typography>
                <Typography variant="body1" fontWeight={600}>
                  {profile.completedRidesCount ?? 0}
                </Typography>
              </Grid>
              <Grid item xs={12} sm={4}>
                <Typography variant="caption" color="text.secondary" display="block">
                  {t("publicProfile.noShowCountLabel")}
                </Typography>
                <Typography
                  variant="body1"
                  fontWeight={600}
                  color={(profile.noShowCount ?? 0) > 0 ? "error.main" : "text.primary"}
                >
                  {profile.noShowCount ?? 0}
                </Typography>
              </Grid>
              <Grid item xs={12} sm={4}>
                <Typography variant="caption" color="text.secondary" display="block">
                  {t("publicProfile.memberSince")}
                </Typography>
                <Typography variant="body1" fontWeight={600}>
                  {profile.memberSince
                    ? ToTextHelper.dateOnlyToText(profile.memberSince, lang)
                    : "-"}
                </Typography>
              </Grid>
            </Grid>

            {profile.bio || hasTravelerVibe(profile) ? (
              <Box>
                {profile.bio ? (
                  <Typography
                    variant="body2"
                    sx={{
                      whiteSpace: "pre-line",
                      mb: hasTravelerVibe(profile) ? 1 : 0,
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

            <Box>
              <Typography variant="subtitle2" gutterBottom>
                {t("publicProfile.reviewsTitle", { count: totalReviews })}
              </Typography>
              {reviews.length === 0 ? (
                <Typography variant="body2" color="text.secondary">
                  {t("publicProfile.noReviews")}
                </Typography>
              ) : (
                <Stack spacing={1.5}>
                  {reviews.map((review) => (
                    <ReviewCard key={review.id} review={review} lang={lang} />
                  ))}
                </Stack>
              )}
            </Box>

            <Box>
              <Link
                component={RouterLink}
                to={`/users/${userId}`}
                underline="hover"
                variant="body2"
              >
                {t("publicProfile.viewFullProfile")}
              </Link>
            </Box>
          </Stack>
        )}
      </Paper>
    </Collapse>
  );
};

export default PosterTrustPreview;
