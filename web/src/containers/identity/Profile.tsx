import DeleteOutlineIcon from "@mui/icons-material/DeleteOutline";
import DownloadIcon from "@mui/icons-material/Download";
import PhotoCameraIcon from "@mui/icons-material/PhotoCamera";
import {
  Alert,
  AlertTitle,
  Autocomplete,
  Box,
  Button,
  Card,
  CardContent,
  Chip,
  CircularProgress,
  Container,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  MenuItem,
  Skeleton,
  Stack,
  Tab,
  Tabs,
  TextField,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { Controller, useForm } from "react-hook-form";
import { useNavigate, useSearchParams } from "react-router-dom";
import { useTranslation } from "react-i18next";
import type { Chattiness, MusicPreference } from "../../api/types";
import Errors from "../../components/Errors";
import UserAvatar from "../../components/common/UserAvatar";
import ActiveSessionsSection from "../../components/profile/ActiveSessionsSection";
import BlockedUsersSection from "../../components/profile/BlockedUsersSection";
import ChangePasswordSection from "../../components/profile/ChangePasswordSection";
import NotificationPreferencesSection from "../../components/profile/NotificationPreferencesSection";
import SavedAlertsSection from "../../components/profile/SavedAlertsSection";
import SavedLocationsSection from "../../components/profile/SavedLocationsSection";
import SavedVehiclesSection from "../../components/profile/SavedVehiclesSection";
import RatingBadge from "../../components/reviews/RatingBadge";
import VerifiedEmailBadge from "../../components/reviews/VerifiedEmailBadge";
import { AppContext } from "../../context/AppContext";
import { EMPTY_AUTH } from "../../helpers/authStorage";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import {
  CHATTINESS_OPTIONS,
  formatSpokenLanguageChipLabel,
  formatSpokenLanguageOptionLabel,
  getChattinessLabel,
  getMusicPreferenceLabel,
  getTravelerLanguageOptions,
  MAX_BIO_LENGTH,
  MAX_SPOKEN_LANGUAGES,
  MUSIC_PREFERENCE_OPTIONS,
} from "../../helpers/travelerProfileHelpers";
import {
  BACKEND_LOCALE_OPTIONS,
  normalizeBackendLocale,
  normalizeLanguage,
  setAppLanguage,
} from "../../i18n";
import { AccountService } from "../../services/AccountService";
import { createProfileSchema, ProfileFormValues } from "../../validation/schemas";

type ProfileTab = "account" | "vehicles" | "locations" | "alerts" | "blocks";

const Profile = () => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const appState = useContext(AppContext);
  const navigate = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const rawTab = searchParams.get("tab");
  const activeTab: ProfileTab =
    rawTab === "vehicles" || rawTab === "locations" || rawTab === "alerts" || rawTab === "blocks"
      ? rawTab
      : "account";

  const handleTabChange = (_event: React.SyntheticEvent, nextTab: ProfileTab) => {
    const next = new URLSearchParams(searchParams);
    if (nextTab === "account") {
      next.delete("tab");
    } else {
      next.set("tab", nextTab);
    }
    setSearchParams(next);
  };

  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [backendErrors, setBackendErrors] = useState<string[]>([]);
  const [saveSuccess, setSaveSuccess] = useState(false);
  const [deleteDialogOpen, setDeleteDialogOpen] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [upcomingMatchCount, setUpcomingMatchCount] = useState(0);
  const [emailConfirmed, setEmailConfirmed] = useState(false);
  const [savedEmail, setSavedEmail] = useState("");
  const [noShowCooldownUntilUtc, setNoShowCooldownUntilUtc] = useState<string | null>(null);
  const [resendingVerification, setResendingVerification] = useState(false);
  const [resendSuccess, setResendSuccess] = useState(false);
  const [resendErrors, setResendErrors] = useState<string[]>([]);
  const [exporting, setExporting] = useState(false);
  const [exportSuccess, setExportSuccess] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);
  const [ratingSummary, setRatingSummary] = useState<{
    averageRating?: number | null;
    reviewCount?: number;
  }>({});
  const [avatarUrl, setAvatarUrl] = useState<string | null>(null);
  const [avatarName, setAvatarName] = useState<{ firstName: string; lastName: string }>({
    firstName: appState.auth.firstname ?? "",
    lastName: appState.auth.lastname ?? "",
  });
  const [avatarUploading, setAvatarUploading] = useState(false);
  const [avatarRemoving, setAvatarRemoving] = useState(false);
  const [avatarSuccess, setAvatarSuccess] = useState<string | null>(null);
  const [avatarError, setAvatarError] = useState<string | null>(null);
  const avatarInputRef = useRef<HTMLInputElement | null>(null);

  const schema = useMemo(() => createProfileSchema(t, savedEmail), [t, savedEmail]);

  const {
    control,
    register,
    handleSubmit,
    reset,
    trigger,
    watch,
    formState: { errors, isSubmitting },
  } = useForm<ProfileFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      firstName: "",
      lastName: "",
      email: "",
      currentPassword: "",
      phoneNumber: "",
      preferredLocale: "",
      bio: "",
      chattiness: "",
      musicPreference: "",
      spokenLanguages: [],
    },
  });

  const watchedEmail = watch("email") ?? "";
  const isEmailChanged =
    Boolean(savedEmail) && watchedEmail.trim().toLowerCase() !== savedEmail.trim().toLowerCase();
  const watchedBio = watch("bio") ?? "";
  const watchedSpokenLanguages = watch("spokenLanguages");
  const languageOptions = useMemo(
    () => getTravelerLanguageOptions(watchedSpokenLanguages),
    [watchedSpokenLanguages]
  );

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof ProfileFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const loadControllerRef = useRef<AbortController | null>(null);
  const authRef = useRef(appState.auth);
  authRef.current = appState.auth;
  const hasToken = Boolean(appState.auth.token);

  const loadProfile = useCallback(async () => {
    const token = authRef.current.token;
    if (!hasToken || !token) {
      return;
    }
    loadControllerRef.current?.abort();
    const controller = new AbortController();
    loadControllerRef.current = controller;

    setLoading(true);
    setLoadError(null);
    const result = await AccountService.getProfile(token, controller.signal);
    if (controller.signal.aborted || result.aborted) {
      return;
    }
    if (result.ok && result.data) {
      setEmailConfirmed(Boolean(result.data.emailConfirmed));
      setNoShowCooldownUntilUtc(result.data.noShowCooldownUntilUtc ?? null);
      setUpcomingMatchCount(result.data.upcomingMatchCount ?? 0);
      setAvatarUrl(result.data.avatarUrl ?? null);
      setAvatarName({
        firstName: result.data.firstName ?? "",
        lastName: result.data.lastName ?? "",
      });
      setRatingSummary({
        averageRating: result.data.averageRating,
        reviewCount: result.data.reviewCount,
      });
      const loadedEmail = result.data.email ?? "";
      setSavedEmail(loadedEmail);
      reset({
        firstName: result.data.firstName ?? "",
        lastName: result.data.lastName ?? "",
        email: loadedEmail,
        currentPassword: "",
        phoneNumber: result.data.phoneNumber ?? "",
        preferredLocale: normalizeBackendLocale(result.data.preferredLocale),
        bio: result.data.bio ?? "",
        chattiness: result.data.chattiness ?? "",
        musicPreference: result.data.musicPreference ?? "",
        spokenLanguages: result.data.spokenLanguages ?? [],
      });
    } else {
      setLoadError(result.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [hasToken, reset]);

  useEffect(() => {
    void loadProfile();
    return () => {
      loadControllerRef.current?.abort();
    };
  }, [loadProfile]);

  const onSubmit = async (values: ProfileFormValues) => {
    const currentAuth = appState.getAuth?.() ?? authRef.current;
    const token = currentAuth.token;
    if (!token) {
      return;
    }
    setBackendErrors([]);
    setSaveSuccess(false);

    const emailChanged =
      Boolean(savedEmail) && values.email.trim().toLowerCase() !== savedEmail.trim().toLowerCase();

    const result = await AccountService.updateProfile(
      {
        firstName: values.firstName.trim(),
        lastName: values.lastName.trim(),
        email: values.email.trim(),
        ...(emailChanged ? { currentPassword: values.currentPassword ?? "" } : {}),
        phoneNumber: values.phoneNumber?.trim() || null,
        ...(values.preferredLocale ? { preferredLocale: values.preferredLocale } : {}),
        bio: values.bio?.trim() || null,
        chattiness: values.chattiness ? (values.chattiness as Chattiness) : null,
        musicPreference: values.musicPreference
          ? (values.musicPreference as MusicPreference)
          : null,
        spokenLanguages: values.spokenLanguages ?? [],
      },
      token
    );

    if (result.ok && result.data) {
      const updatedFirstName = result.data.firstName ?? values.firstName.trim();
      const updatedLastName = result.data.lastName ?? values.lastName.trim();
      const updatedEmail = result.data.email ?? values.email.trim();
      const latestAuth = appState.getAuth?.() ?? authRef.current;
      const refreshedJwt = result.data.jwtResponse;
      const nextToken = refreshedJwt?.token || latestAuth.token;
      const nextRefreshToken = refreshedJwt?.refreshToken || latestAuth.refreshToken;
      appState.setState({
        ...latestAuth,
        token: nextToken,
        ...(nextRefreshToken ? { refreshToken: nextRefreshToken } : {}),
        firstname: updatedFirstName,
        lastname: updatedLastName,
      });
      setSavedEmail(updatedEmail);
      reset({
        firstName: updatedFirstName,
        lastName: updatedLastName,
        email: updatedEmail,
        currentPassword: "",
        phoneNumber: result.data.phoneNumber ?? "",
        preferredLocale: normalizeBackendLocale(
          result.data.preferredLocale ?? values.preferredLocale
        ),
        bio: result.data.bio ?? "",
        chattiness: result.data.chattiness ?? "",
        musicPreference: result.data.musicPreference ?? "",
        spokenLanguages: result.data.spokenLanguages ?? [],
      });
      setEmailConfirmed(Boolean(result.data.emailConfirmed));
      setNoShowCooldownUntilUtc(result.data.noShowCooldownUntilUtc ?? null);
      setAvatarName({
        firstName: updatedFirstName,
        lastName: updatedLastName,
      });
      setResendSuccess(false);
      setResendErrors([]);
      const savedLocale = normalizeBackendLocale(
        result.data.preferredLocale ?? values.preferredLocale
      );
      if (savedLocale) {
        void setAppLanguage(normalizeLanguage(savedLocale));
      }
      setSaveSuccess(true);
    } else {
      setBackendErrors(result.messages ?? [t("profile.saveFailed")]);
    }
  };

  const handleResendVerification = async () => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }
    setResendingVerification(true);
    setResendSuccess(false);
    setResendErrors([]);
    const result = await AccountService.resendConfirmationEmail(token);
    setResendingVerification(false);

    if (result.ok) {
      setResendSuccess(true);
      return;
    }

    if (result.statusCode === 429) {
      setResendErrors(
        result.messages && result.messages.length > 0 ? result.messages : [t("auth.rateLimited")]
      );
      return;
    }

    setResendErrors(
      result.messages && result.messages.length > 0
        ? result.messages
        : [t("profile.resendVerificationFailed")]
    );
  };

  const handleExportData = async () => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }

    setExporting(true);
    setExportSuccess(false);
    setExportError(null);

    const result = await AccountService.exportData(token);
    setExporting(false);

    if (!result.ok || !result.data) {
      if (result.statusCode === 429) {
        setExportError(result.messages?.filter(Boolean).join(" ") || t("auth.rateLimited"));
        return;
      }
      setExportError(result.messages?.filter(Boolean).join(" ") || t("profile.exportFailed"));
      return;
    }

    const json = JSON.stringify(result.data, null, 2);
    const blob = new Blob([json], { type: "application/json" });
    if (typeof URL.createObjectURL === "function") {
      const objectUrl = URL.createObjectURL(blob);
      const anchor = document.createElement("a");
      anchor.href = objectUrl;
      anchor.download = "rideshare-data-export.json";
      document.body.appendChild(anchor);
      anchor.click();
      document.body.removeChild(anchor);
      if (typeof URL.revokeObjectURL === "function") {
        URL.revokeObjectURL(objectUrl);
      }
    }
    setExportSuccess(true);
  };

  const handleConfirmDelete = async () => {
    const token = appState.auth.token;
    if (!token) {
      return;
    }
    setDeleting(true);
    setBackendErrors([]);
    const result = await AccountService.deleteProfile(token);
    setDeleting(false);
    setDeleteDialogOpen(false);

    if (result.ok) {
      appState.setState(EMPTY_AUTH);
      navigate("/");
    } else {
      setBackendErrors(result.messages ?? [t("profile.deleteFailed")]);
    }
  };

  const handleAvatarFileSelected = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = "";
    if (!file) {
      return;
    }

    setAvatarSuccess(null);
    setAvatarError(null);

    const allowedTypes = new Set(["image/jpeg", "image/jpg", "image/png", "image/webp"]);
    if (file.type && !allowedTypes.has(file.type.toLowerCase())) {
      setAvatarError(t("profile.avatar.invalidType"));
      return;
    }

    const maxBytes = 2 * 1024 * 1024;
    if (file.size > maxBytes) {
      setAvatarError(t("profile.avatar.fileTooLarge"));
      return;
    }

    const currentAuth = appState.getAuth?.() ?? authRef.current;
    const token = currentAuth.token;
    if (!token) {
      return;
    }

    setAvatarUploading(true);
    const result = await AccountService.uploadAvatar(file, token);
    setAvatarUploading(false);

    if (result.ok && result.data) {
      setAvatarUrl(result.data.avatarUrl);
      setAvatarSuccess(t("profile.avatar.uploadSuccess"));
    } else {
      setAvatarError(
        result.messages?.filter(Boolean).join(" ") || t("profile.avatar.uploadFailed")
      );
    }
  };

  const handleRemoveAvatar = async () => {
    const currentAuth = appState.getAuth?.() ?? authRef.current;
    const token = currentAuth.token;
    if (!token) {
      return;
    }

    setAvatarSuccess(null);
    setAvatarError(null);
    setAvatarRemoving(true);
    const result = await AccountService.deleteAvatar(token);
    setAvatarRemoving(false);

    if (result.ok) {
      setAvatarUrl(null);
      setAvatarSuccess(t("profile.avatar.removeSuccess"));
    } else {
      setAvatarError(
        result.messages?.filter(Boolean).join(" ") || t("profile.avatar.removeFailed")
      );
    }
  };

  const cooldownDateMs = noShowCooldownUntilUtc ? new Date(noShowCooldownUntilUtc).getTime() : NaN;
  const isCooldownActive = Boolean(
    noShowCooldownUntilUtc && !Number.isNaN(cooldownDateMs) && cooldownDateMs > Date.now()
  );

  return (
    <Container maxWidth="md" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Stack
            direction="row"
            justifyContent="space-between"
            alignItems="center"
            flexWrap="wrap"
            spacing={1}
            px={2}
            sx={{ mb: 1 }}
          >
            <Typography variant="h4" component="h1">
              {t("profile.title")}
            </Typography>
            {!loading && loadError === null ? (
              <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
                <VerifiedEmailBadge verified={emailConfirmed} />
                <RatingBadge
                  averageRating={ratingSummary.averageRating}
                  reviewCount={ratingSummary.reviewCount}
                  showNoReviews
                />
              </Stack>
            ) : null}
          </Stack>

          {!loading && loadError === null && isCooldownActive ? (
            <Box px={2} sx={{ mb: 2 }}>
              <Alert severity="warning">
                <AlertTitle>{t("profile.cooldownBannerTitle")}</AlertTitle>
                {t("profile.cooldownBannerBody", {
                  date: ToTextHelper.dateToText(noShowCooldownUntilUtc, lang),
                })}
              </Alert>
            </Box>
          ) : null}

          <Box sx={{ borderBottom: 1, borderColor: "divider", mb: 2, px: 2 }}>
            <Tabs
              value={activeTab}
              onChange={handleTabChange}
              variant="scrollable"
              scrollButtons="auto"
              aria-label={t("profile.tabsLabel")}
            >
              <Tab value="account" label={t("profile.tabAccount")} />
              <Tab value="vehicles" label={t("profile.tabVehicles")} />
              <Tab value="locations" label={t("profile.tabLocations")} />
              <Tab value="alerts" label={t("profile.tabAlerts")} />
              <Tab value="blocks" label={t("profile.tabBlocks")} />
            </Tabs>
          </Box>

          {activeTab === "vehicles" ? (
            <SavedVehiclesSection />
          ) : activeTab === "locations" ? (
            <SavedLocationsSection />
          ) : activeTab === "alerts" ? (
            <SavedAlertsSection />
          ) : activeTab === "blocks" ? (
            <BlockedUsersSection />
          ) : loading ? (
            <Stack spacing={2} px={2} py={1}>
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
              <Skeleton variant="rectangular" height={48} />
            </Stack>
          ) : loadError !== null ? (
            <Box px={2} py={1}>
              <Alert
                severity="error"
                action={
                  <Button color="inherit" size="small" onClick={() => void loadProfile()}>
                    {t("common.retry")}
                  </Button>
                }
              >
                {loadError || t("profile.loadFailed")}
              </Alert>
            </Box>
          ) : (
            <Box
              component="form"
              noValidate
              autoComplete="off"
              onSubmit={handleSubmit(onSubmit)}
              px={2}
              sx={{ "& .MuiTextField-root": { my: 1 } }}
            >
              {!emailConfirmed ? (
                <Alert
                  severity="warning"
                  sx={{ mb: 2 }}
                  action={
                    <Button
                      color="inherit"
                      size="small"
                      disabled={resendingVerification}
                      startIcon={
                        resendingVerification ? (
                          <CircularProgress size={14} color="inherit" />
                        ) : null
                      }
                      onClick={() => void handleResendVerification()}
                    >
                      {t("profile.resendVerificationButton")}
                    </Button>
                  }
                >
                  {t("profile.emailUnverifiedBanner")}
                </Alert>
              ) : null}
              {resendSuccess ? (
                <Alert severity="success" sx={{ mb: 2 }}>
                  {t("profile.resendVerificationSuccess")}
                </Alert>
              ) : null}
              {resendErrors.length > 0 ? <Errors messages={resendErrors} /> : null}
              {saveSuccess ? (
                <Alert severity="success" sx={{ mb: 2 }}>
                  {t("profile.saveSuccess")}
                </Alert>
              ) : null}

              <Box sx={{ mb: 3 }}>
                <Stack
                  direction={{ xs: "column", sm: "row" }}
                  spacing={2}
                  alignItems={{ xs: "flex-start", sm: "center" }}
                >
                  <UserAvatar
                    firstName={avatarName.firstName}
                    lastName={avatarName.lastName}
                    avatarUrl={avatarUrl}
                    size={72}
                  />
                  <Box sx={{ flex: 1, minWidth: 0 }}>
                    <Typography variant="subtitle1" fontWeight={600}>
                      {t("profile.avatar.title")}
                    </Typography>
                    <Typography variant="body2" color="text.secondary" sx={{ mb: 1 }}>
                      {t("profile.avatar.hint")}
                    </Typography>
                    <input
                      ref={avatarInputRef}
                      type="file"
                      accept="image/jpeg,image/png,image/webp"
                      aria-label={t("profile.avatar.uploadButton")}
                      hidden
                      onChange={(e) => void handleAvatarFileSelected(e)}
                    />
                    <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
                      <Button
                        variant="outlined"
                        size="small"
                        disabled={avatarUploading || avatarRemoving}
                        startIcon={
                          avatarUploading ? (
                            <CircularProgress size={16} color="inherit" />
                          ) : (
                            <PhotoCameraIcon />
                          )
                        }
                        onClick={() => avatarInputRef.current?.click()}
                      >
                        {avatarUrl
                          ? t("profile.avatar.changeButton")
                          : t("profile.avatar.uploadButton")}
                      </Button>
                      {avatarUrl ? (
                        <Button
                          variant="text"
                          color="error"
                          size="small"
                          disabled={avatarUploading || avatarRemoving}
                          startIcon={
                            avatarRemoving ? (
                              <CircularProgress size={16} color="inherit" />
                            ) : (
                              <DeleteOutlineIcon />
                            )
                          }
                          onClick={() => void handleRemoveAvatar()}
                        >
                          {t("profile.avatar.removeButton")}
                        </Button>
                      ) : null}
                    </Stack>
                  </Box>
                </Stack>
                {avatarError ? (
                  <Alert severity="error" sx={{ mt: 1.5 }}>
                    {avatarError}
                  </Alert>
                ) : null}
                {avatarSuccess ? (
                  <Alert severity="success" sx={{ mt: 1.5 }}>
                    {avatarSuccess}
                  </Alert>
                ) : null}
              </Box>

              <TextField
                required
                id="profile-firstName"
                label={t("auth.firstName")}
                variant="standard"
                fullWidth
                error={Boolean(errors.firstName)}
                helperText={errors.firstName?.message}
                {...register("firstName")}
              />
              <TextField
                required
                id="profile-lastName"
                label={t("auth.lastName")}
                variant="standard"
                fullWidth
                error={Boolean(errors.lastName)}
                helperText={errors.lastName?.message}
                {...register("lastName")}
              />
              <TextField
                id="profile-phoneNumber"
                label={t("auth.phone")}
                type="tel"
                variant="standard"
                fullWidth
                error={Boolean(errors.phoneNumber)}
                helperText={errors.phoneNumber?.message}
                {...register("phoneNumber")}
              />
              <TextField
                required
                id="profile-email"
                label={t("auth.email")}
                type="email"
                variant="standard"
                fullWidth
                error={Boolean(errors.email)}
                helperText={errors.email?.message}
                {...register("email")}
              />
              {isEmailChanged ? (
                <TextField
                  required
                  id="profile-emailCurrentPassword"
                  label={t("profile.emailChangeCurrentPassword")}
                  type="password"
                  variant="standard"
                  fullWidth
                  autoComplete="current-password"
                  error={Boolean(errors.currentPassword)}
                  helperText={
                    errors.currentPassword?.message || t("profile.emailChangePasswordHint")
                  }
                  {...register("currentPassword")}
                />
              ) : null}

              <Controller
                name="preferredLocale"
                control={control}
                render={({ field }) => (
                  <TextField
                    select
                    id="profile-preferredLocale"
                    label={t("profile.preferredLocaleLabel")}
                    variant="standard"
                    fullWidth
                    value={field.value ?? ""}
                    onChange={field.onChange}
                    onBlur={field.onBlur}
                    helperText={t("profile.preferredLocaleHelper")}
                  >
                    <MenuItem value="">{t("profile.traveler.notSpecified")}</MenuItem>
                    {BACKEND_LOCALE_OPTIONS.map((option) => (
                      <MenuItem key={option.value} value={option.value}>
                        {option.label}
                      </MenuItem>
                    ))}
                  </TextField>
                )}
              />

              <Divider sx={{ my: 3 }} />

              <Box data-testid="traveler-profile-section">
                <Typography variant="h6" gutterBottom>
                  {t("profile.traveler.sectionTitle")}
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
                  {t("profile.traveler.sectionDescription")}
                </Typography>

                <TextField
                  id="profile-bio"
                  label={t("profile.traveler.bioLabel")}
                  placeholder={t("profile.traveler.bioPlaceholder")}
                  multiline
                  minRows={2}
                  maxRows={4}
                  fullWidth
                  error={Boolean(errors.bio)}
                  helperText={
                    errors.bio?.message ??
                    t("profile.traveler.bioCounter", {
                      count: watchedBio.length,
                      max: MAX_BIO_LENGTH,
                    })
                  }
                  inputProps={{ maxLength: MAX_BIO_LENGTH + 50 }}
                  {...register("bio")}
                />

                <Stack direction={{ xs: "column", sm: "row" }} spacing={2} sx={{ mt: 1 }}>
                  <Controller
                    name="chattiness"
                    control={control}
                    render={({ field }) => (
                      <TextField
                        {...field}
                        value={field.value ?? ""}
                        select
                        id="profile-chattiness"
                        label={t("profile.traveler.chattinessLabel")}
                        fullWidth
                      >
                        <MenuItem value="">{t("profile.traveler.notSpecified")}</MenuItem>
                        {CHATTINESS_OPTIONS.map((opt) => (
                          <MenuItem key={opt} value={opt}>
                            {getChattinessLabel(opt, t)}
                          </MenuItem>
                        ))}
                      </TextField>
                    )}
                  />

                  <Controller
                    name="musicPreference"
                    control={control}
                    render={({ field }) => (
                      <TextField
                        {...field}
                        value={field.value ?? ""}
                        select
                        id="profile-musicPreference"
                        label={t("profile.traveler.musicLabel")}
                        fullWidth
                      >
                        <MenuItem value="">{t("profile.traveler.notSpecified")}</MenuItem>
                        {MUSIC_PREFERENCE_OPTIONS.map((opt) => (
                          <MenuItem key={opt} value={opt}>
                            {getMusicPreferenceLabel(opt, t)}
                          </MenuItem>
                        ))}
                      </TextField>
                    )}
                  />
                </Stack>

                <Controller
                  name="spokenLanguages"
                  control={control}
                  render={({ field }) => (
                    <Autocomplete
                      multiple
                      id="profile-spokenLanguages"
                      options={languageOptions}
                      value={field.value ?? []}
                      onChange={(_event, nextValue) => {
                        field.onChange(nextValue.slice(0, MAX_SPOKEN_LANGUAGES));
                      }}
                      getOptionLabel={(code) => formatSpokenLanguageOptionLabel(code, lang)}
                      getOptionDisabled={(option) =>
                        (field.value?.length ?? 0) >= MAX_SPOKEN_LANGUAGES &&
                        !(field.value ?? []).includes(option)
                      }
                      renderTags={(value, getTagProps) =>
                        value.map((option, index) => (
                          <Chip
                            {...getTagProps({ index })}
                            key={option}
                            size="small"
                            label={formatSpokenLanguageChipLabel(option, lang)}
                          />
                        ))
                      }
                      renderInput={(params) => (
                        <TextField
                          {...params}
                          label={t("profile.traveler.languagesLabel")}
                          placeholder={t("profile.traveler.languagesPlaceholder")}
                          error={Boolean(errors.spokenLanguages)}
                          helperText={
                            errors.spokenLanguages?.message ??
                            t("profile.traveler.languagesHint", { max: MAX_SPOKEN_LANGUAGES })
                          }
                        />
                      )}
                      sx={{ mt: 1 }}
                    />
                  )}
                />
              </Box>

              {backendErrors.length > 0 ? <Errors messages={backendErrors} /> : null}

              <Button
                variant="contained"
                type="submit"
                size="large"
                sx={{ my: 2 }}
                fullWidth
                disabled={isSubmitting}
                startIcon={isSubmitting ? <CircularProgress size={18} color="inherit" /> : null}
              >
                {t("common.saveChanges")}
              </Button>
            </Box>
          )}

          {activeTab === "account" && !loading && loadError === null ? (
            <Box px={2}>
              <Divider sx={{ my: 3 }} />

              <ChangePasswordSection />

              <Divider sx={{ my: 3 }} />

              <ActiveSessionsSection />

              <Divider sx={{ my: 3 }} />

              <NotificationPreferencesSection />

              <Divider sx={{ my: 3 }} />

              <Box>
                <Typography variant="h6" gutterBottom>
                  {t("profile.exportSectionTitle")}
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
                  {t("profile.exportSectionDescription")}
                </Typography>
                {exportError ? (
                  <Alert severity="error" sx={{ mb: 2 }}>
                    {exportError}
                  </Alert>
                ) : null}
                {exportSuccess ? (
                  <Alert severity="success" sx={{ mb: 2 }}>
                    {t("profile.exportSuccess")}
                  </Alert>
                ) : null}
                <Button
                  variant="outlined"
                  onClick={() => void handleExportData()}
                  disabled={exporting}
                  startIcon={
                    exporting ? <CircularProgress size={16} color="inherit" /> : <DownloadIcon />
                  }
                >
                  {t("profile.exportButton")}
                </Button>
              </Box>

              <Divider sx={{ my: 3 }} />

              <Box>
                <Typography variant="h6" color="error" gutterBottom>
                  {t("profile.deleteSectionTitle")}
                </Typography>
                <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
                  {t("profile.deleteSectionDescription")}
                </Typography>
                <Button
                  variant="outlined"
                  color="error"
                  onClick={() => setDeleteDialogOpen(true)}
                  disabled={deleting}
                >
                  {t("profile.deleteButton")}
                </Button>
              </Box>
            </Box>
          ) : null}
        </CardContent>
      </Card>

      <Dialog
        open={deleteDialogOpen}
        onClose={() => (deleting ? undefined : setDeleteDialogOpen(false))}
        aria-labelledby="delete-account-dialog-title"
      >
        <DialogTitle id="delete-account-dialog-title">{t("profile.deleteDialogTitle")}</DialogTitle>
        <DialogContent>
          <DialogContentText>{t("profile.deleteDialogDescription")}</DialogContentText>
          {upcomingMatchCount > 0 ? (
            <Alert severity="warning" sx={{ mt: 2 }}>
              {t("profile.deleteAffectedMatchesWarning", { count: upcomingMatchCount })}
            </Alert>
          ) : (
            <Typography variant="body2" color="text.secondary" sx={{ mt: 1.5 }}>
              {t("profile.deleteAffectedMatchesCount", { count: 0 })}
            </Typography>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteDialogOpen(false)} disabled={deleting}>
            {t("common.cancel")}
          </Button>
          <Button
            onClick={() => void handleConfirmDelete()}
            color="error"
            variant="contained"
            disabled={deleting}
            startIcon={deleting ? <CircularProgress size={16} color="inherit" /> : null}
          >
            {t("common.deletePermanently")}
          </Button>
        </DialogActions>
      </Dialog>
    </Container>
  );
};

export default Profile;
