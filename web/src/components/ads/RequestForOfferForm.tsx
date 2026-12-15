import { zodResolver } from "@hookform/resolvers/zod";
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  FormControl,
  Grid,
  InputLabel,
  MenuItem,
  Paper,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { useEffect, useMemo, useRef } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { StopLocationModel } from "../../api/types";
import {
  computeEstimatedPickupIso,
  computeSegmentUnitPrice,
  getSegmentRemainingSeats,
  roundCurrency,
} from "../../helpers/multiStopHelpers";
import { ToTextHelper } from "../../helpers/ToTextHelper";
import { normalizeLanguage } from "../../i18n";
import { createRequestFormSchema, type RequestFormValues } from "../../validation/schemas";
import { resolveInstantBookIneligibleMessage } from "./InstantBookBadge";

export interface RequestForOfferFormProps {
  defaultCount: number;
  defaultPrice: number;
  instantBookEnabled?: boolean;
  instantBookEligible?: boolean | null;
  instantBookIneligibleReason?: string | null;
  instantBookMinRating?: number | null;
  startCity?: string | null;
  destinationCity?: string | null;
  startLat?: number | null;
  startLng?: number | null;
  destLat?: number | null;
  destLng?: number | null;
  startAt?: string | null;
  stopLocations?: StopLocationModel[];
  legRemainingSeatCounts?: number[] | null;
  totalSeats?: number;
  initialPickupStopId?: string | null;
  initialDropoffStopId?: string | null;
  initialPersonCount?: number;
  initialPrice?: number;
  initialDescription?: string | null;
  isEditing?: boolean;
  onSubmit: (values: RequestFormValues) => Promise<void>;
  onCancel: () => void;
}

const RequestForOfferForm = ({
  defaultCount,
  defaultPrice,
  instantBookEnabled = false,
  instantBookEligible = null,
  instantBookIneligibleReason = null,
  instantBookMinRating = null,
  startCity,
  destinationCity,
  startLat,
  startLng,
  destLat,
  destLng,
  startAt,
  stopLocations,
  legRemainingSeatCounts,
  totalSeats,
  initialPickupStopId,
  initialDropoffStopId,
  initialPersonCount,
  initialPrice,
  initialDescription,
  isEditing = false,
  onSubmit,
  onCancel,
}: RequestForOfferFormProps) => {
  const { t, i18n } = useTranslation();
  const lang = normalizeLanguage(i18n.language);
  const priceEditedManuallyRef = useRef(false);
  const totalSeatCapacity = totalSeats ?? defaultCount;
  const schemaRef = useRef<ReturnType<typeof createRequestFormSchema>>(
    createRequestFormSchema(Math.max(1, defaultCount), t)
  );

  const orderedStops = useMemo(
    () =>
      [...(stopLocations ?? [])]
        .filter((s) => Boolean(s.id))
        .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0)),
    [stopLocations]
  );
  const hasStops = orderedStops.length > 0;

  const resolvedInitialPersonCount = initialPersonCount ?? 1;
  const resolvedInitialPrice = initialPrice ?? defaultPrice;
  const resolvedInitialDescription = initialDescription ?? "";

  const {
    register,
    handleSubmit,
    reset,
    setValue,
    trigger,
    watch,
    formState: { errors, isSubmitting },
  } = useForm<RequestFormValues>({
    resolver: (values, context, options) =>
      zodResolver(schemaRef.current)(values, context, options),
    defaultValues: {
      personCount: resolvedInitialPersonCount,
      price: resolvedInitialPrice,
      description: resolvedInitialDescription,
      pickupStopId: initialPickupStopId ?? "",
      dropoffStopId: initialDropoffStopId ?? "",
    },
  });

  const watchedPersonCount = watch("personCount");
  const watchedPickupStopId = watch("pickupStopId") ?? "";
  const watchedDropoffStopId = watch("dropoffStopId") ?? "";

  const boardIndex = useMemo(() => {
    if (!hasStops || !watchedPickupStopId) return 0;
    const idx = orderedStops.findIndex((s) => s.id === watchedPickupStopId);
    return idx >= 0 ? 1 + idx : 0;
  }, [hasStops, orderedStops, watchedPickupStopId]);

  const validDropoffStops = useMemo(
    () => orderedStops.filter((_, idx) => 1 + idx > boardIndex),
    [boardIndex, orderedStops]
  );

  const alightIndex = useMemo(() => {
    if (!hasStops || !watchedDropoffStopId) return orderedStops.length + 1;
    const idx = orderedStops.findIndex((s) => s.id === watchedDropoffStopId);
    if (idx >= 0 && 1 + idx > boardIndex) {
      return 1 + idx;
    }
    return orderedStops.length + 1;
  }, [boardIndex, hasStops, orderedStops, watchedDropoffStopId]);

  const segmentMaxSeats = useMemo(
    () =>
      hasStops
        ? getSegmentRemainingSeats(legRemainingSeatCounts, boardIndex, alightIndex, defaultCount)
        : Math.max(0, defaultCount),
    [alightIndex, boardIndex, defaultCount, hasStops, legRemainingSeatCounts]
  );

  const effectiveUnitPrice = useMemo(
    () =>
      hasStops
        ? computeSegmentUnitPrice(
            defaultPrice,
            { latitude: startLat, longitude: startLng },
            orderedStops,
            { latitude: destLat, longitude: destLng },
            boardIndex,
            alightIndex
          )
        : defaultPrice,
    [
      alightIndex,
      boardIndex,
      defaultPrice,
      destLat,
      destLng,
      hasStops,
      orderedStops,
      startLat,
      startLng,
    ]
  );

  const estimatedPickupIso = useMemo(
    () =>
      hasStops ? computeEstimatedPickupIso(startAt, orderedStops, boardIndex) : (startAt ?? null),
    [boardIndex, hasStops, orderedStops, startAt]
  );

  const schema = useMemo(() => {
    const base = createRequestFormSchema(Math.max(1, segmentMaxSeats), t);
    if (!hasStops || segmentMaxSeats > 0) {
      return base;
    }
    return base.refine(() => false, {
      message: t("matching.segmentNoSeats"),
      path: ["personCount"],
    }) as unknown as ReturnType<typeof createRequestFormSchema>;
  }, [hasStops, segmentMaxSeats, t]);
  schemaRef.current = schema;

  const displaySeatCount =
    Number.isInteger(watchedPersonCount) && watchedPersonCount >= 1 ? watchedPersonCount : 1;

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof RequestFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  useEffect(() => {
    if (
      errorsRef.current.personCount ||
      (hasStops &&
        segmentMaxSeats > 0 &&
        Number.isFinite(watchedPersonCount) &&
        watchedPersonCount > segmentMaxSeats)
    ) {
      void trigger("personCount");
    }
  }, [hasStops, segmentMaxSeats, trigger, watchedPersonCount]);

  const initialUnitPriceRef = useRef(effectiveUnitPrice);
  initialUnitPriceRef.current = effectiveUnitPrice;

  useEffect(() => {
    const nextCount = initialPersonCount ?? 1;
    const nextPrice = initialPrice ?? defaultPrice;
    const expectedListTotal = roundCurrency(nextCount * initialUnitPriceRef.current);
    priceEditedManuallyRef.current = initialPrice !== undefined && nextPrice !== expectedListTotal;
    reset({
      personCount: nextCount,
      price: nextPrice,
      description: initialDescription ?? "",
      pickupStopId: initialPickupStopId ?? "",
      dropoffStopId: initialDropoffStopId ?? "",
    });
  }, [
    defaultPrice,
    initialDescription,
    initialDropoffStopId,
    initialPersonCount,
    initialPickupStopId,
    initialPrice,
    reset,
  ]);

  useEffect(() => {
    if (!priceEditedManuallyRef.current) {
      setValue("price", roundCurrency(displaySeatCount * effectiveUnitPrice), {
        shouldValidate: true,
      });
    }
  }, [displaySeatCount, effectiveUnitPrice, setValue]);

  const handlePickupChange = (nextPickupId: string) => {
    setValue("pickupStopId", nextPickupId, { shouldDirty: true });
    const nextBoardIdx = nextPickupId
      ? 1 + orderedStops.findIndex((s) => s.id === nextPickupId)
      : 0;
    if (watchedDropoffStopId) {
      const currentAlightIdx = orderedStops.findIndex((s) => s.id === watchedDropoffStopId);
      if (currentAlightIdx < 0 || 1 + currentAlightIdx <= nextBoardIdx) {
        setValue("dropoffStopId", "", { shouldDirty: true });
      }
    }
  };

  const handleFormSubmit = handleSubmit(async (values) => {
    const parsed = schema.safeParse(values);
    if (!parsed.success) {
      await trigger();
      return;
    }
    await onSubmit({
      ...parsed.data,
      pickupStopId: hasStops && values.pickupStopId ? values.pickupStopId : undefined,
      dropoffStopId: hasStops && values.dropoffStopId ? values.dropoffStopId : undefined,
    });
  });

  const personCountRegistration = register("personCount", {
    valueAsNumber: true,
    onChange: (event) => {
      const nextCount = Number(event.target.value);
      if (!priceEditedManuallyRef.current && Number.isInteger(nextCount) && nextCount >= 1) {
        setValue("price", roundCurrency(nextCount * effectiveUnitPrice), { shouldValidate: true });
      }
    },
  });

  const priceRegistration = register("price", {
    valueAsNumber: true,
    onChange: () => {
      priceEditedManuallyRef.current = true;
    },
  });

  const canUseInstantBook = instantBookEnabled && instantBookEligible !== false;
  const showInstantBookIneligibleNotice =
    !isEditing && instantBookEnabled && instantBookEligible === false;

  return (
    <Box
      component="form"
      noValidate
      onSubmit={handleFormSubmit}
      sx={{ "& .MuiTextField-root": { my: 1 } }}
    >
      {showInstantBookIneligibleNotice ? (
        <Alert severity="info" variant="outlined" sx={{ mb: 1.5 }}>
          {resolveInstantBookIneligibleMessage(
            instantBookIneligibleReason,
            instantBookMinRating,
            t
          )}
        </Alert>
      ) : null}
      <Grid container spacing={2}>
        {hasStops ? (
          <>
            <Grid item xs={12} sm={6}>
              <FormControl fullWidth size="small" sx={{ mt: 1 }}>
                <InputLabel id="request-pickup-stop-label">
                  {t("matching.pickupStopLabel")}
                </InputLabel>
                <Select
                  labelId="request-pickup-stop-label"
                  id="request-pickup-stop-select"
                  label={t("matching.pickupStopLabel")}
                  value={watchedPickupStopId}
                  disabled={isEditing}
                  onChange={(e) => handlePickupChange(e.target.value)}
                >
                  <MenuItem value="">
                    {t("matching.routeOriginOption", { city: startCity || "-" })}
                  </MenuItem>
                  {orderedStops.map((stop) => (
                    <MenuItem key={stop.id} value={stop.id!}>
                      {stop.city}
                      {typeof stop.estimatedOffsetMinutes === "number"
                        ? ` (${t("ads.stops.offsetShort", { minutes: stop.estimatedOffsetMinutes })})`
                        : ""}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
            </Grid>
            <Grid item xs={12} sm={6}>
              <FormControl fullWidth size="small" sx={{ mt: 1 }}>
                <InputLabel id="request-dropoff-stop-label">
                  {t("matching.dropoffStopLabel")}
                </InputLabel>
                <Select
                  labelId="request-dropoff-stop-label"
                  id="request-dropoff-stop-select"
                  label={t("matching.dropoffStopLabel")}
                  value={watchedDropoffStopId}
                  disabled={isEditing}
                  onChange={(e) => setValue("dropoffStopId", e.target.value, { shouldDirty: true })}
                >
                  {validDropoffStops.map((stop) => (
                    <MenuItem key={stop.id} value={stop.id!}>
                      {stop.city}
                      {typeof stop.estimatedOffsetMinutes === "number"
                        ? ` (${t("ads.stops.offsetShort", { minutes: stop.estimatedOffsetMinutes })})`
                        : ""}
                    </MenuItem>
                  ))}
                  <MenuItem value="">
                    {t("matching.routeDestinationOption", { city: destinationCity || "-" })}
                  </MenuItem>
                </Select>
              </FormControl>
            </Grid>
            <Grid item xs={12}>
              <Paper variant="outlined" sx={{ p: 1.5, borderRadius: 2 }}>
                <Stack spacing={0.5}>
                  <Typography variant="body2">
                    {estimatedPickupIso
                      ? t("matching.segmentPreviewEta", {
                          time: ToTextHelper.dateToText(estimatedPickupIso, lang),
                        })
                      : t("ads.stops.offsetNotSpecified")}
                  </Typography>
                  <Typography variant="body2" color="text.secondary">
                    {t("matching.segmentPreviewSeats", {
                      remaining: segmentMaxSeats,
                      total: totalSeatCapacity,
                    })}
                  </Typography>
                </Stack>
              </Paper>
              {segmentMaxSeats <= 0 ? (
                <Alert severity="warning" sx={{ mt: 1 }}>
                  {t("matching.segmentNoSeats")}
                </Alert>
              ) : null}
            </Grid>
          </>
        ) : null}
        <Grid item xs={12} sm={6}>
          <TextField
            required
            type="number"
            label={t("ads.fields.personCount")}
            fullWidth
            size="small"
            error={Boolean(errors.personCount)}
            helperText={errors.personCount?.message}
            {...personCountRegistration}
          />
        </Grid>
        <Grid item xs={12} sm={6}>
          <TextField
            required
            type="number"
            label={t("matching.totalOfferedPriceEur")}
            inputProps={{ step: "0.01" }}
            fullWidth
            size="small"
            error={Boolean(errors.price)}
            helperText={errors.price?.message}
            {...priceRegistration}
          />
        </Grid>
        <Grid item xs={12}>
          <Typography variant="body2" color="text.secondary">
            {t("matching.listedPriceBreakdown", {
              unitPrice: effectiveUnitPrice,
              count: displaySeatCount,
              total: roundCurrency(displaySeatCount * effectiveUnitPrice),
            })}
          </Typography>
        </Grid>
        <Grid item xs={12}>
          <TextField
            label={t("ads.fields.additionalInfo")}
            fullWidth
            size="small"
            multiline
            rows={2}
            error={Boolean(errors.description)}
            helperText={errors.description?.message}
            {...register("description")}
          />
        </Grid>
      </Grid>
      <Stack direction="row" spacing={1.5} sx={{ mt: 1.5 }}>
        <Button
          type="submit"
          variant="contained"
          color={!isEditing && canUseInstantBook ? "success" : "primary"}
          disabled={isSubmitting || (hasStops && segmentMaxSeats <= 0)}
          startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
        >
          {isEditing
            ? t("matching.saveRequest")
            : canUseInstantBook
              ? t("matching.instantBookSend")
              : t("matching.sendRequest")}
        </Button>
        <Button variant="outlined" onClick={onCancel}>
          {t("common.cancel")}
        </Button>
      </Stack>
    </Box>
  );
};

export default RequestForOfferForm;
