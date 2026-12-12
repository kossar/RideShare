import { zodResolver } from "@hookform/resolvers/zod";
import { Box, Button, CircularProgress, Grid, Stack, TextField, Typography } from "@mui/material";
import { useEffect, useMemo, useRef } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { TransportNeedModel, TransportOfferModel } from "../../api/types";
import { createEditAdSchema, type EditAdFormValues } from "../../validation/schemas";
import InstantBookFields from "./InstantBookFields";
import RidePreferencesFields from "./RidePreferencesFields";
import StopLocationsEditor, { type StopRowError } from "./StopLocationsEditor";

export function toDateTimeLocalValue(iso?: string): string {
  if (!iso) return "";
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return "";
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}

function buildEditDefaults(
  ad: TransportNeedModel | TransportOfferModel,
  isNeed: boolean
): EditAdFormValues {
  const offerData = !isNeed ? (ad as TransportOfferModel) : null;
  const needData = isNeed ? (ad as TransportNeedModel) : null;
  return {
    startCountry: ad.startLocation?.country ?? "",
    startProvince: ad.startLocation?.province ?? "",
    startCity: ad.startLocation?.city ?? "",
    startAddress: ad.startLocation?.address ?? "",
    startDescription: ad.startLocation?.description ?? "",
    destCountry: ad.destinationLocation?.country ?? "",
    destProvince: ad.destinationLocation?.province ?? "",
    destCity: ad.destinationLocation?.city ?? "",
    destAddress: ad.destinationLocation?.address ?? "",
    destDescription: ad.destinationLocation?.description ?? "",
    count: isNeed ? (needData?.personCount ?? 1) : (offerData?.availableSeatCount ?? 1),
    price: ad.price ?? 0,
    startAt: toDateTimeLocalValue(ad.startAt),
    description: ad.description ?? "",
    luggageSize: (ad.luggageSize as EditAdFormValues["luggageSize"]) ?? null,
    petsAllowed: ad.petsAllowed ?? null,
    smokingAllowed: ad.smokingAllowed ?? null,
    flexiblePickup: ad.flexiblePickup ?? null,
    stopLocations: offerData
      ? [...(offerData.stopLocations ?? [])]
          .sort((a, b) => (a.orderIndex ?? 0) - (b.orderIndex ?? 0))
          .map((s) => ({
            id: s.id ?? undefined,
            city: s.city ?? "",
            address: s.address ?? "",
            latitude: s.latitude ?? null,
            longitude: s.longitude ?? null,
            estimatedOffsetMinutes: s.estimatedOffsetMinutes ?? null,
            priceFromStart: s.priceFromStart ?? null,
          }))
      : undefined,
    vehicleMake: offerData?.vehicle?.make ?? "",
    vehicleModel: offerData?.vehicle?.model ?? "",
    vehicleNumber: offerData?.vehicle?.number ?? "",
    instantBookEnabled: Boolean(offerData?.instantBookEnabled),
    instantBookVerifiedOnly: Boolean(offerData?.instantBookVerifiedOnly),
    instantBookMinRating: offerData?.instantBookMinRating ?? null,
  };
}

export interface AdEditFormProps {
  ad: TransportNeedModel | TransportOfferModel;
  isNeed: boolean;
  onSave: (values: EditAdFormValues) => Promise<void>;
  onCancel: () => void;
}

const AdEditForm = ({ ad, isNeed, onSave, onCancel }: AdEditFormProps) => {
  const { t, i18n } = useTranslation();
  const schema = useMemo(() => createEditAdSchema(isNeed, t), [isNeed, t]);

  const {
    register,
    handleSubmit,
    reset,
    trigger,
    watch,
    setValue,
    formState: { errors, isSubmitting },
  } = useForm<EditAdFormValues>({
    resolver: zodResolver(schema),
    defaultValues: buildEditDefaults(ad, isNeed),
  });

  const luggageSize = watch("luggageSize");
  const petsAllowed = watch("petsAllowed");
  const smokingAllowed = watch("smokingAllowed");
  const flexiblePickup = watch("flexiblePickup");
  const instantBookEnabled = watch("instantBookEnabled") ?? false;
  const instantBookVerifiedOnly = watch("instantBookVerifiedOnly") ?? false;
  const instantBookMinRating = watch("instantBookMinRating") ?? null;
  const stopLocations = watch("stopLocations") ?? [];

  const stopRowErrors: StopRowError[] = Array.isArray(errors.stopLocations)
    ? errors.stopLocations.map((item) => ({
        cityError: item?.city?.message,
        offsetError: item?.estimatedOffsetMinutes?.message,
        priceError: item?.priceFromStart?.message,
      }))
    : [];

  useEffect(() => {
    reset(buildEditDefaults(ad, isNeed));
  }, [ad, isNeed, reset]);

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof EditAdFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  return (
    <Box
      component="form"
      noValidate
      onSubmit={handleSubmit(onSave)}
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
            label={isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatCount")}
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

        <Grid item xs={12}>
          <RidePreferencesFields
            value={{
              luggageSize: luggageSize ?? null,
              petsAllowed: petsAllowed ?? null,
              smokingAllowed: smokingAllowed ?? null,
              flexiblePickup: flexiblePickup ?? null,
            }}
            onChange={(next) => {
              setValue(
                "luggageSize",
                (next.luggageSize as EditAdFormValues["luggageSize"]) ?? null,
                { shouldDirty: true }
              );
              setValue("petsAllowed", next.petsAllowed ?? null, { shouldDirty: true });
              setValue("smokingAllowed", next.smokingAllowed ?? null, { shouldDirty: true });
              setValue("flexiblePickup", next.flexiblePickup ?? null, { shouldDirty: true });
            }}
          />
        </Grid>

        {!isNeed ? (
          <>
            <Grid item xs={12}>
              <InstantBookFields
                value={{
                  instantBookEnabled,
                  instantBookVerifiedOnly,
                  instantBookMinRating,
                }}
                onChange={(next) => {
                  setValue("instantBookEnabled", next.instantBookEnabled, { shouldDirty: true });
                  setValue("instantBookVerifiedOnly", next.instantBookVerifiedOnly, {
                    shouldDirty: true,
                  });
                  setValue("instantBookMinRating", next.instantBookMinRating, {
                    shouldDirty: true,
                  });
                }}
              />
            </Grid>
            <Grid item xs={12}>
              <StopLocationsEditor
                stops={stopLocations}
                errors={stopRowErrors}
                onChange={(nextStops) =>
                  setValue("stopLocations", nextStops, { shouldDirty: true, shouldValidate: true })
                }
              />
            </Grid>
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
        <Button variant="outlined" onClick={onCancel} disabled={isSubmitting}>
          {t("common.cancel")}
        </Button>
      </Stack>
    </Box>
  );
};

export default AdEditForm;
