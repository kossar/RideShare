import { zodResolver } from "@hookform/resolvers/zod";
import {
  Box,
  Button,
  Checkbox,
  CircularProgress,
  FormControlLabel,
  Grid,
  MenuItem,
  Stack,
  TextField,
} from "@mui/material";
import { useEffect, useMemo, useRef } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type { VehicleModel } from "../../api/types";
import { formatVehicleTitle } from "../../helpers/adWizardHelpers";
import { createOfferFormSchema, type OfferFormValues } from "../../validation/schemas";

export interface OfferForNeedFormProps {
  defaultCount: number;
  defaultPrice: number;
  savedVehicles: VehicleModel[];
  selectedVehicleId: string;
  onSelectVehicle: (vehicleId: string) => void;
  onSubmit: (values: OfferFormValues) => Promise<void>;
  onCancel: () => void;
}

const OfferForNeedForm = ({
  defaultCount,
  defaultPrice,
  savedVehicles,
  selectedVehicleId,
  onSelectVehicle,
  onSubmit,
  onCancel,
}: OfferForNeedFormProps) => {
  const { t, i18n } = useTranslation();

  const schema = useMemo(
    () => createOfferFormSchema(Math.max(1, defaultCount), t, Boolean(selectedVehicleId)),
    [defaultCount, selectedVehicleId, t]
  );

  const {
    register,
    handleSubmit,
    reset,
    trigger,
    clearErrors,
    formState: { errors, isSubmitting },
  } = useForm<OfferFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      vehicleMake: "",
      vehicleModel: "",
      vehicleColor: "",
      vehicleNumber: "",
      saveVehicleToProfile: false,
      availableSeatCount: Math.max(1, defaultCount),
      price: defaultPrice,
      description: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof OfferFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  useEffect(() => {
    reset({
      vehicleMake: "",
      vehicleModel: "",
      vehicleColor: "",
      vehicleNumber: "",
      saveVehicleToProfile: false,
      availableSeatCount: Math.max(1, defaultCount),
      price: defaultPrice,
      description: "",
    });
  }, [defaultCount, defaultPrice, reset]);

  return (
    <Box
      component="form"
      noValidate
      onSubmit={handleSubmit(onSubmit)}
      sx={{ "& .MuiTextField-root": { my: 1 } }}
    >
      <Grid container spacing={2}>
        {savedVehicles.length > 0 ? (
          <Grid item xs={12}>
            <TextField
              select
              label={t("wizard.selectSavedVehicle")}
              value={selectedVehicleId}
              onChange={(e) => {
                onSelectVehicle(e.target.value);
                clearErrors(["vehicleMake", "vehicleModel", "vehicleColor", "vehicleNumber"]);
              }}
              fullWidth
              size="small"
            >
              <MenuItem value="">{t("wizard.enterNewVehicle")}</MenuItem>
              {savedVehicles.map((v) => {
                const label = formatVehicleTitle(v) || t("common.vehicle");
                return (
                  <MenuItem key={v.id} value={v.id ?? ""}>
                    {v.number ? `${label} (${v.number})` : label}
                  </MenuItem>
                );
              })}
            </TextField>
          </Grid>
        ) : null}

        {!selectedVehicleId ? (
          <>
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleMake")}
                fullWidth
                size="small"
                error={Boolean(errors.vehicleMake)}
                helperText={errors.vehicleMake?.message}
                {...register("vehicleMake")}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleModel")}
                fullWidth
                size="small"
                error={Boolean(errors.vehicleModel)}
                helperText={errors.vehicleModel?.message}
                {...register("vehicleModel")}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleColor")}
                fullWidth
                size="small"
                error={Boolean(errors.vehicleColor)}
                helperText={errors.vehicleColor?.message}
                inputProps={{ maxLength: 64 }}
                {...register("vehicleColor")}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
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
            <Grid item xs={12}>
              <FormControlLabel
                control={<Checkbox {...register("saveVehicleToProfile")} />}
                label={t("wizard.saveVehicleToProfile")}
              />
            </Grid>
          </>
        ) : null}

        <Grid item xs={12} sm={6}>
          <TextField
            required
            type="number"
            label={t("ads.fields.availableSeatCount")}
            fullWidth
            size="small"
            error={Boolean(errors.availableSeatCount)}
            helperText={errors.availableSeatCount?.message}
            {...register("availableSeatCount", { valueAsNumber: true })}
          />
        </Grid>
        <Grid item xs={12} sm={6}>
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
          disabled={isSubmitting}
          startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
        >
          {t("matching.sendOffer")}
        </Button>
        <Button variant="outlined" onClick={onCancel}>
          {t("common.cancel")}
        </Button>
      </Stack>
    </Box>
  );
};

export default OfferForNeedForm;
