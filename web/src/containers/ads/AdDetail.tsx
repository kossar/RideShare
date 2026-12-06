import { FlagOutlined as FlagIcon } from "@mui/icons-material";
import {
  Alert,
  Box,
  Button,
  Card,
  CardContent,
  CardHeader,
  Chip,
  CircularProgress,
  Container,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Divider,
  Grid,
  Link,
  Skeleton,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { zodResolver } from "@hookform/resolvers/zod";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { z } from "zod";
import type {
  CreateUpdateLocationModel,
  TransportNeedModel,
  TransportOfferModel,
} from "../../api/types";
import RatingBadge from "../../components/reviews/RatingBadge";
import ReportDialog from "../../components/moderation/ReportDialog";
import Errors from "../../components/Errors";
import RideMatchingSection from "../../components/ads/RideMatchingSection";
import { CTransportNeeds, CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";

export type AdDetailType = "need" | "offer";

export interface AdDetailProps {
  type: AdDetailType;
}

function createEditAdSchema(isNeed: boolean, t: TFunction) {
  return z.object({
    startCountry: z.string().trim().min(1, t("validation.startCountryRequired")).max(128),
    startProvince: z.string().trim().max(128).optional(),
    startCity: z.string().trim().min(1, t("validation.startCityRequired")).max(128),
    startAddress: z.string().trim().min(1, t("validation.startAddressRequired")).max(256),
    startDescription: z.string().trim().max(512).optional(),
    destCountry: z.string().trim().min(1, t("validation.destCountryRequired")).max(128),
    destProvince: z.string().trim().max(128).optional(),
    destCity: z.string().trim().min(1, t("validation.destCityRequired")).max(128),
    destAddress: z.string().trim().min(1, t("validation.destAddressRequired")).max(256),
    destDescription: z.string().trim().max(512).optional(),
    count: z
      .number({ message: t("validation.countNumber") })
      .int()
      .min(1, t("validation.countMin"))
      .max(50),
    price: z
      .number({ message: t("validation.priceNumber") })
      .min(0, t("validation.priceNonNegative")),
    startAt: z.string().min(1, t("validation.startAtRequired")),
    description: z.string().trim().max(512).optional(),
    vehicleMake: z.string().trim().max(128).optional(),
    vehicleModel: z.string().trim().max(128).optional(),
    vehicleNumber: isNeed
      ? z.string().trim().max(32).optional()
      : z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
  });
}

type EditAdFormValues = z.infer<ReturnType<typeof createEditAdSchema>>;

function toDateTimeLocalValue(iso?: string): string {
  if (!iso) return "";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "";
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function formatLocationLine(loc?: CreateUpdateLocationModel): string {
  if (!loc) return "-";
  return [loc.address, loc.city, loc.province, loc.country].filter(Boolean).join(", ");
}

const AdDetail = ({ type }: AdDetailProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const { id } = useParams<{ id: string }>();
  const [searchParams] = useSearchParams();
  const autoEditRequested = searchParams.get("edit") === "1";
  const autoEditHandledRef = useRef(false);
  const appState = useContext(AppContext);
  const navigate = useNavigate();

  const isNeed = type === "need";
  const endpoint = isNeed ? CTransportNeeds : CTransportOffers;
  const listPath = isNeed ? "/transportneeds" : "/transportoffers";

  const [ad, setAd] = useState<TransportNeedModel | TransportOfferModel | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [isEditing, setIsEditing] = useState(false);
  const [saveSuccess, setSaveSuccess] = useState(false);
  const [actionErrors, setActionErrors] = useState<string[]>([]);
  const [deleteDialogOpen, setDeleteDialogOpen] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const [reportDialogOpen, setReportDialogOpen] = useState(false);
  const [reportSuccess, setReportSuccess] = useState(false);
  const requestIdRef = useRef(0);

  const schema = useMemo(() => createEditAdSchema(isNeed, t), [isNeed, t]);

  const {
    register,
    handleSubmit,
    reset,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<EditAdFormValues>({
    resolver: zodResolver(schema),
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof EditAdFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  const populateForm = useCallback(
    (data: TransportNeedModel | TransportOfferModel) => {
      const offerData = !isNeed ? (data as TransportOfferModel) : null;
      const needData = isNeed ? (data as TransportNeedModel) : null;
      reset({
        startCountry: data.startLocation?.country ?? "",
        startProvince: data.startLocation?.province ?? "",
        startCity: data.startLocation?.city ?? "",
        startAddress: data.startLocation?.address ?? "",
        startDescription: data.startLocation?.description ?? "",
        destCountry: data.destinationLocation?.country ?? "",
        destProvince: data.destinationLocation?.province ?? "",
        destCity: data.destinationLocation?.city ?? "",
        destAddress: data.destinationLocation?.address ?? "",
        destDescription: data.destinationLocation?.description ?? "",
        count: isNeed ? (needData?.personCount ?? 1) : (offerData?.availableSeatCount ?? 1),
        price: data.price ?? 0,
        startAt: toDateTimeLocalValue(data.startAt),
        description: data.description ?? "",
        vehicleMake: offerData?.vehicle?.make ?? "",
        vehicleModel: offerData?.vehicle?.model ?? "",
        vehicleNumber: offerData?.vehicle?.number ?? "",
      });
    },
    [isNeed, reset]
  );

  const loadControllerRef = useRef<AbortController | null>(null);

  const loadAd = useCallback(async () => {
    const token = appState.auth.token;
    if (!id || !token) {
      setLoading(false);
      return;
    }

    loadControllerRef.current?.abort();
    const controller = new AbortController();
    loadControllerRef.current = controller;

    const reqId = ++requestIdRef.current;
    setLoading(true);
    setLoadError(null);
    const result = await BaseService.get<TransportNeedModel | TransportOfferModel>(
      endpoint,
      id,
      token,
      controller.signal
    );
    if (reqId !== requestIdRef.current || controller.signal.aborted || result.aborted) {
      return;
    }
    if (result.ok && result.data) {
      setAd(result.data);
      populateForm(result.data);
      if (autoEditRequested && result.data.isOwner && !autoEditHandledRef.current) {
        autoEditHandledRef.current = true;
        setIsEditing(true);
      }
    } else {
      setLoadError(result.messages?.filter(Boolean).join(" ") || "");
    }
    setLoading(false);
  }, [appState.auth.token, autoEditRequested, endpoint, id, populateForm]);

  useEffect(() => {
    autoEditHandledRef.current = false;
    setIsEditing(false);
    setSaveSuccess(false);
    setActionErrors([]);
    void loadAd();
    return () => {
      requestIdRef.current += 1;
      loadControllerRef.current?.abort();
    };
  }, [loadAd]);

  const onSaveEdit = async (values: EditAdFormValues) => {
    const token = appState.auth.token;
    if (!id || !token || !ad) return;

    setActionErrors([]);
    setSaveSuccess(false);

    const parsedDate = new Date(values.startAt);
    if (Number.isNaN(parsedDate.getTime())) {
      setActionErrors([t("ads.detail.invalidStartAt")]);
      return;
    }
    if (parsedDate.getTime() <= Date.now()) {
      setActionErrors([t("ads.detail.startAtMustBeFuture")]);
      return;
    }

    const startAddressUnchanged =
      values.startCountry.trim() === (ad.startLocation?.country ?? "") &&
      values.startCity.trim() === (ad.startLocation?.city ?? "") &&
      values.startAddress.trim() === (ad.startLocation?.address ?? "");

    const startLocation: CreateUpdateLocationModel = {
      id: ad.startLocation?.id,
      country: values.startCountry.trim(),
      province: values.startProvince?.trim() || null,
      city: values.startCity.trim(),
      address: values.startAddress.trim(),
      description: values.startDescription?.trim() || null,
      latitude: startAddressUnchanged ? (ad.startLocation?.latitude ?? null) : null,
      longitude: startAddressUnchanged ? (ad.startLocation?.longitude ?? null) : null,
    };

    const destAddressUnchanged =
      values.destCountry.trim() === (ad.destinationLocation?.country ?? "") &&
      values.destCity.trim() === (ad.destinationLocation?.city ?? "") &&
      values.destAddress.trim() === (ad.destinationLocation?.address ?? "");

    const destinationLocation: CreateUpdateLocationModel = {
      id: ad.destinationLocation?.id,
      country: values.destCountry.trim(),
      province: values.destProvince?.trim() || null,
      city: values.destCity.trim(),
      address: values.destAddress.trim(),
      description: values.destDescription?.trim() || null,
      latitude: destAddressUnchanged ? (ad.destinationLocation?.latitude ?? null) : null,
      longitude: destAddressUnchanged ? (ad.destinationLocation?.longitude ?? null) : null,
    };

    const payload = isNeed
      ? ({
          id: ad.id,
          userId: ad.userId,
          startLocation,
          destinationLocation,
          personCount: values.count,
          price: values.price,
          isAd: ad.isAd ?? true,
          description: values.description?.trim() || null,
          startAt: parsedDate.toISOString(),
        } as TransportNeedModel)
      : ({
          id: ad.id,
          userId: ad.userId,
          startLocation,
          destinationLocation,
          vehicle: {
            id: (ad as TransportOfferModel).vehicle?.id,
            make: values.vehicleMake?.trim() || null,
            model: values.vehicleModel?.trim() || null,
            number: values.vehicleNumber?.trim() ?? "",
          },
          availableSeatCount: values.count,
          price: values.price,
          isAd: ad.isAd ?? true,
          description: values.description?.trim() || null,
          startAt: parsedDate.toISOString(),
        } as TransportOfferModel);

    const result = await BaseService.put(endpoint, id, payload, token);
    if (result.ok) {
      setIsEditing(false);
      setSaveSuccess(true);
      await loadAd();
    } else {
      setActionErrors(result.messages ?? [t("ads.detail.updateFailed")]);
    }
  };

  const handleConfirmDelete = async () => {
    const token = appState.auth.token;
    if (!id || !token) return;

    setDeleting(true);
    setActionErrors([]);
    const result = await BaseService.delete(endpoint, id, token);
    setDeleting(false);
    setDeleteDialogOpen(false);

    if (result.ok) {
      navigate(listPath);
    } else {
      setActionErrors(result.messages ?? [t("ads.detail.deleteFailed")]);
    }
  };

  const count = ad
    ? isNeed
      ? ((ad as TransportNeedModel).personCount ?? 0)
      : ((ad as TransportOfferModel).availableSeatCount ?? 0)
    : 0;
  const countLabel = t("common.seat", { count });
  const offerVehicle = !isNeed && ad ? (ad as TransportOfferModel).vehicle : null;
  const isExpired = Boolean(
    ad?.startAt &&
    !Number.isNaN(new Date(ad.startAt).getTime()) &&
    new Date(ad.startAt).getTime() <= Date.now()
  );

  return (
    <Container maxWidth="md" sx={{ my: 4 }}>
      <Box sx={{ mb: 2 }}>
        <Button variant="text" onClick={() => navigate(listPath)}>
          &larr; {t("ads.detail.backToList")}
        </Button>
      </Box>

      {loading ? (
        <Card>
          <CardContent>
            <Stack spacing={2}>
              <Skeleton variant="text" height={40} width="60%" />
              <Skeleton variant="rectangular" height={120} />
              <Skeleton variant="rectangular" height={100} />
            </Stack>
          </CardContent>
        </Card>
      ) : loadError !== null || !ad ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void loadAd()}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError !== null ? loadError || t("ads.detail.loadFailed") : t("ads.detail.notFound")}
        </Alert>
      ) : (
        <Card>
          <CardHeader
            sx={{
              bgcolor: isNeed ? "primary.main" : "info.main",
              color: isNeed ? "primary.contrastText" : "info.contrastText",
            }}
            title={
              isNeed
                ? t("ads.detail.needHeading", { count, unit: countLabel })
                : t("ads.detail.offerHeading", { count, unit: countLabel })
            }
            titleTypographyProps={{ component: "h1", variant: "h5" }}
            subheader={
              ad.createdAt
                ? t("ads.card.createdAt", { date: ToTextHelper.dateToText(ad.createdAt, lang) })
                : undefined
            }
            subheaderTypographyProps={{ color: "inherit" }}
            action={
              <Stack direction="row" spacing={1} sx={{ mt: 1, mr: 1 }}>
                {isExpired ? (
                  <Chip label={t("ads.detail.expired")} size="small" color="warning" />
                ) : null}
                {ad.isOwner ? (
                  <Chip
                    label={t("ads.detail.yourAd")}
                    size="small"
                    sx={{ bgcolor: "background.paper", color: "text.primary" }}
                  />
                ) : null}
              </Stack>
            }
          />

          <CardContent>
            {ad.isOwner && isExpired ? (
              <Alert
                severity="warning"
                sx={{ mb: 2 }}
                action={
                  !isEditing ? (
                    <Button
                      color="inherit"
                      size="small"
                      onClick={() => {
                        setSaveSuccess(false);
                        setActionErrors([]);
                        setIsEditing(true);
                      }}
                    >
                      {t("ads.detail.reschedule")}
                    </Button>
                  ) : undefined
                }
              >
                {t("ads.detail.expiredOwnerHint")}
              </Alert>
            ) : null}

            {saveSuccess ? (
              <Alert severity="success" sx={{ mb: 2 }}>
                {t("ads.detail.updatedSuccess")}
              </Alert>
            ) : null}

            {actionErrors.length > 0 ? <Errors messages={actionErrors} /> : null}

            {isEditing ? (
              <Box
                component="form"
                noValidate
                onSubmit={handleSubmit(onSaveEdit)}
                sx={{ "& .MuiTextField-root": { my: 1 } }}
              >
                <Typography variant="h6" gutterBottom>
                  {t("ads.detail.editTitle")}
                </Typography>

                <Grid container spacing={2}>
                  <Grid item xs={12} md={6}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.startLocation")}
                    </Typography>
                    <TextField
                      required
                      label={t("ads.fields.country")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.startCountry)}
                      helperText={errors.startCountry?.message}
                      {...register("startCountry")}
                    />
                    <TextField
                      label={t("ads.fields.province")}
                      fullWidth
                      size="small"
                      {...register("startProvince")}
                    />
                    <TextField
                      required
                      label={t("ads.fields.city")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.startCity)}
                      helperText={errors.startCity?.message}
                      {...register("startCity")}
                    />
                    <TextField
                      required
                      label={t("ads.fields.address")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.startAddress)}
                      helperText={errors.startAddress?.message}
                      {...register("startAddress")}
                    />
                    <TextField
                      label={t("ads.fields.startDescription")}
                      fullWidth
                      size="small"
                      {...register("startDescription")}
                    />
                  </Grid>

                  <Grid item xs={12} md={6}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.destinationLocation")}
                    </Typography>
                    <TextField
                      required
                      label={t("ads.fields.destCountry")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.destCountry)}
                      helperText={errors.destCountry?.message}
                      {...register("destCountry")}
                    />
                    <TextField
                      label={t("ads.fields.destProvince")}
                      fullWidth
                      size="small"
                      {...register("destProvince")}
                    />
                    <TextField
                      required
                      label={t("ads.fields.destCity")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.destCity)}
                      helperText={errors.destCity?.message}
                      {...register("destCity")}
                    />
                    <TextField
                      required
                      label={t("ads.fields.destAddress")}
                      fullWidth
                      size="small"
                      error={Boolean(errors.destAddress)}
                      helperText={errors.destAddress?.message}
                      {...register("destAddress")}
                    />
                    <TextField
                      label={t("ads.fields.destDescription")}
                      fullWidth
                      size="small"
                      {...register("destDescription")}
                    />
                  </Grid>

                  <Grid item xs={12} sm={4}>
                    <TextField
                      required
                      type="number"
                      label={
                        isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatCount")
                      }
                      fullWidth
                      size="small"
                      error={Boolean(errors.count)}
                      helperText={errors.count?.message}
                      {...register("count", { valueAsNumber: true })}
                    />
                  </Grid>
                  <Grid item xs={12} sm={4}>
                    <TextField
                      required
                      type="number"
                      label={t("ads.fields.priceEur")}
                      inputProps={{ step: "0.01" }}
                      fullWidth
                      size="small"
                      error={Boolean(errors.price)}
                      helperText={errors.price?.message}
                      {...register("price", { valueAsNumber: true })}
                    />
                  </Grid>
                  <Grid item xs={12} sm={4}>
                    <TextField
                      required
                      type="datetime-local"
                      label={t("ads.fields.startAt")}
                      fullWidth
                      size="small"
                      InputLabelProps={{ shrink: true }}
                      error={Boolean(errors.startAt)}
                      helperText={errors.startAt?.message}
                      {...register("startAt")}
                    />
                  </Grid>

                  <Grid item xs={12}>
                    <TextField
                      label={t("ads.fields.adDescription")}
                      multiline
                      rows={3}
                      fullWidth
                      size="small"
                      error={Boolean(errors.description)}
                      helperText={errors.description?.message}
                      {...register("description")}
                    />
                  </Grid>

                  {!isNeed ? (
                    <>
                      <Grid item xs={12} sm={4}>
                        <TextField
                          label={t("ads.fields.vehicleMake")}
                          fullWidth
                          size="small"
                          {...register("vehicleMake")}
                        />
                      </Grid>
                      <Grid item xs={12} sm={4}>
                        <TextField
                          label={t("ads.fields.vehicleModel")}
                          fullWidth
                          size="small"
                          {...register("vehicleModel")}
                        />
                      </Grid>
                      <Grid item xs={12} sm={4}>
                        <TextField
                          required
                          label={t("ads.fields.vehicleNumber")}
                          fullWidth
                          size="small"
                          error={Boolean(errors.vehicleNumber)}
                          helperText={errors.vehicleNumber?.message}
                          {...register("vehicleNumber")}
                        />
                      </Grid>
                    </>
                  ) : null}
                </Grid>

                <Stack direction="row" spacing={2} sx={{ mt: 2 }}>
                  <Button
                    type="submit"
                    variant="contained"
                    disabled={isSubmitting}
                    startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
                  >
                    {t("common.save")}
                  </Button>
                  <Button
                    variant="outlined"
                    onClick={() => {
                      setIsEditing(false);
                      setActionErrors([]);
                      populateForm(ad);
                    }}
                    disabled={isSubmitting}
                  >
                    {t("common.cancel")}
                  </Button>
                </Stack>
              </Box>
            ) : (
              <Stack spacing={3}>
                <Grid container spacing={3}>
                  <Grid item xs={12} md={6}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.startLocation")}
                    </Typography>
                    <Typography variant="body1">{formatLocationLine(ad.startLocation)}</Typography>
                    {ad.startLocation?.description ? (
                      <Typography variant="body2" color="text.secondary">
                        {ad.startLocation.description}
                      </Typography>
                    ) : null}
                  </Grid>

                  <Grid item xs={12} md={6}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.destinationLocation")}
                    </Typography>
                    <Typography variant="body1">
                      {formatLocationLine(ad.destinationLocation)}
                    </Typography>
                    {ad.destinationLocation?.description ? (
                      <Typography variant="body2" color="text.secondary">
                        {ad.destinationLocation.description}
                      </Typography>
                    ) : null}
                  </Grid>

                  <Grid item xs={12} sm={4}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.startAt")}
                    </Typography>
                    <Typography variant="body1">
                      {ad.startAt ? ToTextHelper.dateToText(ad.startAt, lang) : "-"}
                    </Typography>
                  </Grid>

                  <Grid item xs={12} sm={4}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatsShort")}
                    </Typography>
                    <Typography variant="body1">{count}</Typography>
                  </Grid>

                  <Grid item xs={12} sm={4}>
                    <Typography variant="subtitle2" color="text.secondary">
                      {t("ads.fields.price")}
                    </Typography>
                    <Typography variant="h6" color="primary.main">
                      {ad.price ?? 0} €
                    </Typography>
                  </Grid>

                  {ad.description ? (
                    <Grid item xs={12}>
                      <Typography variant="subtitle2" color="text.secondary">
                        {t("ads.fields.additionalInfo")}
                      </Typography>
                      <Typography variant="body1">{ad.description}</Typography>
                    </Grid>
                  ) : null}

                  {offerVehicle ? (
                    <Grid item xs={12}>
                      <Typography variant="subtitle2" color="text.secondary">
                        {t("ads.fields.vehicle")}
                      </Typography>
                      <Typography variant="body1">
                        {[offerVehicle.make, offerVehicle.model].filter(Boolean).join(" ") ||
                          t("common.vehicle")}
                        {offerVehicle.number ? ` (${offerVehicle.number})` : ""}
                      </Typography>
                    </Grid>
                  ) : null}
                </Grid>

                <Divider />

                <Box>
                  <Typography variant="h6" gutterBottom>
                    {t("ads.detail.contactDetails")}
                  </Typography>
                  {ad.poster ? (
                    <Stack spacing={0.5}>
                      <Stack
                        direction="row"
                        spacing={1}
                        alignItems="center"
                        flexWrap="wrap"
                        useFlexGap
                      >
                        <Typography variant="body1">
                          <strong>{t("ads.detail.name")}:</strong>{" "}
                          {[ad.poster.firstName, ad.poster.lastName].filter(Boolean).join(" ")}
                        </Typography>
                        <RatingBadge
                          averageRating={ad.poster.averageRating}
                          reviewCount={ad.poster.reviewCount}
                        />
                      </Stack>
                      {ad.poster.email ? (
                        <Typography variant="body1">
                          <strong>{t("auth.email")}:</strong>{" "}
                          <Link href={`mailto:${ad.poster.email}`}>{ad.poster.email}</Link>
                        </Typography>
                      ) : null}
                      <Typography variant="body1">
                        <strong>{t("auth.phone")}:</strong>{" "}
                        {ad.poster.phoneNumber ? (
                          <Link href={`tel:${ad.poster.phoneNumber}`}>{ad.poster.phoneNumber}</Link>
                        ) : (
                          t("common.notProvided")
                        )}
                      </Typography>
                    </Stack>
                  ) : (
                    <Typography variant="body2" color="text.secondary">
                      {t("ads.detail.noContactDetails")}
                    </Typography>
                  )}
                </Box>

                {ad.isOwner ? (
                  <>
                    <Divider />
                    <Stack direction="row" spacing={2}>
                      <Button
                        variant="contained"
                        color={isExpired ? "warning" : "primary"}
                        onClick={() => {
                          setSaveSuccess(false);
                          setActionErrors([]);
                          setIsEditing(true);
                        }}
                      >
                        {isExpired ? t("ads.detail.reschedule") : t("common.edit")}
                      </Button>
                      <Button
                        variant="outlined"
                        color="error"
                        onClick={() => setDeleteDialogOpen(true)}
                        disabled={deleting}
                      >
                        {t("common.delete")}
                      </Button>
                    </Stack>
                  </>
                ) : appState.auth.token ? (
                  <Box>
                    {reportSuccess ? (
                      <Alert
                        severity="success"
                        onClose={() => setReportSuccess(false)}
                        sx={{ mb: 1.5 }}
                      >
                        {t("moderation.submitSuccess")}
                      </Alert>
                    ) : null}
                    <Button
                      size="small"
                      variant="text"
                      color="error"
                      startIcon={<FlagIcon fontSize="small" />}
                      onClick={() => setReportDialogOpen(true)}
                    >
                      {t("moderation.reportButton")}
                    </Button>
                  </Box>
                ) : null}

                {ad.id && appState.auth.token ? (
                  <>
                    <Divider />
                    <RideMatchingSection
                      key={ad.id}
                      type={type}
                      adId={ad.id}
                      isOwner={Boolean(ad.isOwner)}
                      defaultCount={count}
                      defaultPrice={ad.price ?? 0}
                      jwt={appState.auth.token}
                    />
                  </>
                ) : null}
              </Stack>
            )}
          </CardContent>
        </Card>
      )}

      <Dialog
        open={deleteDialogOpen}
        onClose={() => (deleting ? undefined : setDeleteDialogOpen(false))}
        aria-labelledby="delete-ad-dialog-title"
      >
        <DialogTitle id="delete-ad-dialog-title">{t("ads.detail.deleteDialogTitle")}</DialogTitle>
        <DialogContent>
          <DialogContentText>{t("ads.detail.deleteDialogDescription")}</DialogContentText>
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
            {t("common.delete")}
          </Button>
        </DialogActions>
      </Dialog>

      {ad && !ad.isOwner && appState.auth.token ? (
        <ReportDialog
          open={reportDialogOpen}
          targetAdId={ad.id!}
          targetAdType={type === "need" ? "Need" : "Offer"}
          jwt={appState.auth.token}
          onClose={() => setReportDialogOpen(false)}
          onSubmitted={() => setReportSuccess(true)}
        />
      ) : null}
    </Container>
  );
};

export default AdDetail;
