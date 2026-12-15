import { zodResolver } from "@hookform/resolvers/zod";
import LocationOnRoundedIcon from "@mui/icons-material/LocationOnRounded";
import {
  Box,
  Button,
  Chip,
  CircularProgress,
  FormControl,
  Grid,
  InputLabel,
  MenuItem,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { AdapterDateFns } from "@mui/x-date-pickers/AdapterDateFnsV3";
import { DateTimePicker } from "@mui/x-date-pickers/DateTimePicker";
import { LocalizationProvider } from "@mui/x-date-pickers/LocalizationProvider";
import { enUS } from "date-fns/locale/en-US";
import { et } from "date-fns/locale/et";
import { useContext, useEffect, useMemo, useRef, useState } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import type {
  GeocodeSuggestionModel,
  LocationModel,
  TransportNeedModel,
  TransportOfferModel,
  VehicleModel,
} from "../../api/types";
import { CLocations, CVehicles } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import {
  deduplicateSavedLocations,
  formatLocationLabel,
  formatVehicleTitle,
} from "../../helpers/adWizardHelpers";
import { computeOfferEditSeatFloor, getOrderedBookedStopIds } from "../../helpers/multiStopHelpers";
import { normalizeLanguage } from "../../i18n";
import { BaseService } from "../../services/BaseService";
import { createEditAdSchema, type EditAdFormValues } from "../../validation/schemas";
import LocationAutocomplete from "../LocationAutocomplete";
import DepartureTimePresets from "./DepartureTimePresets";
import InstantBookFields from "./InstantBookFields";
import PaymentMethodFields from "./PaymentMethodFields";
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
    startLocationId: ad.startLocationId ?? "",
    startCountry: ad.startLocation?.country ?? "",
    startProvince: ad.startLocation?.province ?? "",
    startCity: ad.startLocation?.city ?? "",
    startAddress: ad.startLocation?.address ?? "",
    startDescription: ad.startLocation?.description ?? "",
    startLatitude: ad.startLocation?.latitude ?? null,
    startLongitude: ad.startLocation?.longitude ?? null,
    destLocationId: ad.destinationLocationId ?? "",
    destCountry: ad.destinationLocation?.country ?? "",
    destProvince: ad.destinationLocation?.province ?? "",
    destCity: ad.destinationLocation?.city ?? "",
    destAddress: ad.destinationLocation?.address ?? "",
    destDescription: ad.destinationLocation?.description ?? "",
    destLatitude: ad.destinationLocation?.latitude ?? null,
    destLongitude: ad.destinationLocation?.longitude ?? null,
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
    vehicleId: offerData?.vehicleId ?? "",
    vehicleMake: offerData?.vehicle?.make ?? "",
    vehicleModel: offerData?.vehicle?.model ?? "",
    vehicleColor: offerData?.vehicle?.color ?? "",
    vehicleNumber: offerData?.vehicle?.number ?? "",
    acceptedPaymentMethods: offerData ? [...(offerData.acceptedPaymentMethods ?? [])] : undefined,
    paymentInstructions: offerData ? (offerData.paymentInstructions ?? "") : undefined,
    instantBookEnabled: Boolean(offerData?.instantBookEnabled),
    instantBookVerifiedOnly: Boolean(offerData?.instantBookVerifiedOnly),
    instantBookExcludeRecentNoShows: Boolean(offerData?.instantBookExcludeRecentNoShows),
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
  const { auth } = useContext(AppContext);
  const dateLocale = normalizeLanguage(i18n.language) === "en" ? enUS : et;
  const offerAd = !isNeed ? (ad as TransportOfferModel) : null;
  const { occupiedSeats, minEditableSeats } = useMemo(
    () =>
      offerAd ? computeOfferEditSeatFloor(offerAd) : { occupiedSeats: 0, minEditableSeats: 1 },
    [offerAd]
  );
  const bookedStopIds = useMemo(
    () => offerAd?.bookedStopIds?.filter((id): id is string => Boolean(id)) ?? [],
    [offerAd?.bookedStopIds]
  );
  const originalBookedStopOrder = useMemo(
    () => (offerAd ? getOrderedBookedStopIds(offerAd) : []),
    [offerAd]
  );

  const schema = useMemo(
    () => createEditAdSchema(isNeed, t, minEditableSeats, originalBookedStopOrder),
    [isNeed, t, minEditableSeats, originalBookedStopOrder]
  );

  const [savedLocations, setSavedLocations] = useState<LocationModel[]>([]);
  const [savedVehicles, setSavedVehicles] = useState<VehicleModel[]>([]);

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

  useEffect(() => {
    const token = auth.token;
    if (!token) {
      setSavedLocations([]);
      setSavedVehicles([]);
      return;
    }

    const controller = new AbortController();
    const loadSavedReferences = async () => {
      const [locRes, vehRes] = await Promise.all([
        BaseService.getPaged<LocationModel>(
          `${CLocations}?page=1&pageSize=50`,
          token,
          controller.signal
        ),
        !isNeed
          ? BaseService.getPaged<VehicleModel>(
              `${CVehicles}?page=1&pageSize=50`,
              token,
              controller.signal
            )
          : Promise.resolve(null),
      ]);

      if (controller.signal.aborted) {
        return;
      }

      if (locRes.ok && locRes.data && !locRes.aborted) {
        setSavedLocations(locRes.data.items);
      }
      if (vehRes && vehRes.ok && vehRes.data && !vehRes.aborted) {
        setSavedVehicles(vehRes.data.items);
      }
    };

    void loadSavedReferences();
    return () => {
      controller.abort();
    };
  }, [auth.token, isNeed]);

  const startLocationId = watch("startLocationId") ?? "";
  const startCountry = watch("startCountry") ?? "";
  const startProvince = watch("startProvince") ?? "";
  const startCity = watch("startCity") ?? "";
  const startAddress = watch("startAddress") ?? "";
  const startDescription = watch("startDescription") ?? "";
  const startLatitude = watch("startLatitude") ?? null;
  const startLongitude = watch("startLongitude") ?? null;

  const destLocationId = watch("destLocationId") ?? "";
  const destCountry = watch("destCountry") ?? "";
  const destProvince = watch("destProvince") ?? "";
  const destCity = watch("destCity") ?? "";
  const destAddress = watch("destAddress") ?? "";
  const destDescription = watch("destDescription") ?? "";
  const destLatitude = watch("destLatitude") ?? null;
  const destLongitude = watch("destLongitude") ?? null;

  const vehicleId = watch("vehicleId") ?? "";
  const vehicleMake = watch("vehicleMake") ?? "";
  const vehicleModel = watch("vehicleModel") ?? "";
  const vehicleColor = watch("vehicleColor") ?? "";
  const vehicleNumber = watch("vehicleNumber") ?? "";

  const startAt = watch("startAt");
  const startAtDate = useMemo(() => {
    if (!startAt) return null;
    const parsed = new Date(startAt);
    return Number.isNaN(parsed.getTime()) ? null : parsed;
  }, [startAt]);

  const luggageSize = watch("luggageSize");
  const petsAllowed = watch("petsAllowed");
  const smokingAllowed = watch("smokingAllowed");
  const flexiblePickup = watch("flexiblePickup");
  const priceValue = watch("price");
  const acceptedPaymentMethods = watch("acceptedPaymentMethods") ?? [];
  const paymentInstructions = watch("paymentInstructions") ?? "";
  const instantBookEnabled = watch("instantBookEnabled") ?? false;
  const instantBookVerifiedOnly = watch("instantBookVerifiedOnly") ?? false;
  const instantBookExcludeRecentNoShows = watch("instantBookExcludeRecentNoShows") ?? false;
  const instantBookMinRating = watch("instantBookMinRating") ?? null;
  const stopLocations = watch("stopLocations") ?? [];

  const dedupedStartLocations = useMemo(
    () => deduplicateSavedLocations(savedLocations, startLocationId || undefined),
    [savedLocations, startLocationId]
  );
  const dedupedDestLocations = useMemo(
    () => deduplicateSavedLocations(savedLocations, destLocationId || undefined),
    [savedLocations, destLocationId]
  );

  const matchedStartLocationId = dedupedStartLocations.some((l) => l.id === startLocationId)
    ? startLocationId
    : "";
  const matchedDestLocationId = dedupedDestLocations.some((l) => l.id === destLocationId)
    ? destLocationId
    : "";
  const matchedVehicleId = savedVehicles.some((v) => v.id === vehicleId) ? vehicleId : "";

  const stopRowErrors: StopRowError[] = Array.isArray(errors.stopLocations)
    ? errors.stopLocations.map((item) => ({
        cityError: item?.city?.message,
        offsetError: item?.estimatedOffsetMinutes?.message,
        priceError: item?.priceFromStart?.message,
      }))
    : [];
  const stopListError =
    errors.stopLocations?.message ??
    (errors.stopLocations as { root?: { message?: string } } | undefined)?.root?.message;

  const prevAdRef = useRef<{ ad: TransportNeedModel | TransportOfferModel; isNeed: boolean }>({
    ad,
    isNeed,
  });
  useEffect(() => {
    if (prevAdRef.current.ad === ad && prevAdRef.current.isNeed === isNeed) {
      return;
    }
    prevAdRef.current = { ad, isNeed };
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

  const applySavedLocation = (side: "start" | "dest", locationId: string) => {
    const idField = side === "start" ? "startLocationId" : "destLocationId";
    const countryField = side === "start" ? "startCountry" : "destCountry";
    const provinceField = side === "start" ? "startProvince" : "destProvince";
    const cityField = side === "start" ? "startCity" : "destCity";
    const addressField = side === "start" ? "startAddress" : "destAddress";
    const descField = side === "start" ? "startDescription" : "destDescription";
    const latField = side === "start" ? "startLatitude" : "destLatitude";
    const lonField = side === "start" ? "startLongitude" : "destLongitude";

    setValue(idField, locationId, { shouldDirty: true });
    if (!locationId) {
      return;
    }

    const found = savedLocations.find((l) => l.id === locationId);
    if (!found) {
      return;
    }

    setValue(countryField, found.country ?? "", { shouldDirty: true });
    setValue(provinceField, found.province ?? "", { shouldDirty: true });
    setValue(cityField, found.city ?? "", { shouldDirty: true });
    setValue(addressField, found.address ?? "", { shouldDirty: true });
    setValue(descField, found.description ?? "", { shouldDirty: true });
    setValue(latField, found.latitude ?? null, { shouldDirty: true });
    setValue(lonField, found.longitude ?? null, { shouldDirty: true });
    void trigger([countryField, cityField, addressField]);
  };

  const applyAutocompleteSuggestion = (
    side: "start" | "dest",
    suggestion: GeocodeSuggestionModel
  ) => {
    const idField = side === "start" ? "startLocationId" : "destLocationId";
    const countryField = side === "start" ? "startCountry" : "destCountry";
    const provinceField = side === "start" ? "startProvince" : "destProvince";
    const cityField = side === "start" ? "startCity" : "destCity";
    const addressField = side === "start" ? "startAddress" : "destAddress";
    const latField = side === "start" ? "startLatitude" : "destLatitude";
    const lonField = side === "start" ? "startLongitude" : "destLongitude";
    const currentCountry = side === "start" ? startCountry : destCountry;
    const currentCity = side === "start" ? startCity : destCity;
    const currentAddress = side === "start" ? startAddress : destAddress;

    setValue(idField, "", { shouldDirty: true });
    setValue(countryField, suggestion.country || currentCountry || t("common.defaultCountry"), {
      shouldDirty: true,
    });
    setValue(provinceField, suggestion.province ?? "", { shouldDirty: true });
    setValue(cityField, suggestion.city || currentCity, { shouldDirty: true });
    setValue(addressField, suggestion.address || currentAddress, { shouldDirty: true });
    setValue(latField, suggestion.latitude ?? null, { shouldDirty: true });
    setValue(lonField, suggestion.longitude ?? null, { shouldDirty: true });
    void trigger([countryField, cityField, addressField]);
  };

  const handleManualAddressChange = (side: "start" | "dest", clearCoords: boolean) => {
    const idField = side === "start" ? "startLocationId" : "destLocationId";
    setValue(idField, "", { shouldDirty: true });
    if (clearCoords) {
      const latField = side === "start" ? "startLatitude" : "destLatitude";
      const lonField = side === "start" ? "startLongitude" : "destLongitude";
      setValue(latField, null, { shouldDirty: true });
      setValue(lonField, null, { shouldDirty: true });
    }
  };

  const applySavedVehicle = (selectedId: string) => {
    setValue("vehicleId", selectedId, { shouldDirty: true });
    if (!selectedId) {
      return;
    }
    const found = savedVehicles.find((v) => v.id === selectedId);
    if (!found) {
      return;
    }
    setValue("vehicleMake", found.make ?? "", { shouldDirty: true });
    setValue("vehicleModel", found.model ?? "", { shouldDirty: true });
    setValue("vehicleColor", found.color ?? "", { shouldDirty: true });
    setValue("vehicleNumber", found.number ?? "", { shouldDirty: true, shouldValidate: true });
  };

  const handleManualVehicleChange = () => {
    setValue("vehicleId", "", { shouldDirty: true });
  };

  const hasStartCoords = typeof startLatitude === "number" && typeof startLongitude === "number";
  const hasDestCoords = typeof destLatitude === "number" && typeof destLongitude === "number";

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
          <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 1 }}>
            {t("ads.fields.startLocation")}
          </Typography>
          {dedupedStartLocations.length > 0 ? (
            <Box sx={{ mb: 1.5 }}>
              <Stack direction="row" flexWrap="wrap" gap={0.75} sx={{ mb: 1 }}>
                {dedupedStartLocations.slice(0, 6).map((loc) => {
                  const isSelected = matchedStartLocationId === loc.id;
                  return (
                    <Chip
                      key={loc.id}
                      icon={<LocationOnRoundedIcon fontSize="small" />}
                      label={formatLocationLabel(loc) || loc.country || loc.id}
                      clickable
                      size="small"
                      color={isSelected ? "primary" : "default"}
                      variant={isSelected ? "filled" : "outlined"}
                      aria-pressed={isSelected}
                      onClick={() => applySavedLocation("start", loc.id!)}
                    />
                  );
                })}
              </Stack>
              <FormControl fullWidth size="small">
                <InputLabel id="edit-start-location-select-label">
                  {t("wizard.selectSavedLocation")}
                </InputLabel>
                <Select
                  labelId="edit-start-location-select-label"
                  id="edit-start-location-select"
                  label={t("wizard.selectSavedLocation")}
                  value={matchedStartLocationId}
                  onChange={(e) => applySavedLocation("start", e.target.value)}
                >
                  <MenuItem value="">
                    <em>{t("wizard.enterNewLocation")}</em>
                  </MenuItem>
                  {dedupedStartLocations.map((loc) => (
                    <MenuItem key={loc.id} value={loc.id!}>
                      {[loc.city, loc.address, loc.country].filter(Boolean).join(", ")}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
            </Box>
          ) : null}

          <LocationAutocomplete
            id="edit-start-autocomplete"
            onSelectSuggestion={(suggestion) => applyAutocompleteSuggestion("start", suggestion)}
          />

          {hasStartCoords ? (
            <Box sx={{ mb: 1 }}>
              <Chip
                icon={<LocationOnRoundedIcon fontSize="small" />}
                size="small"
                color="primary"
                variant="outlined"
                label={t("wizard.locationCoordinatesBadge", {
                  lat: startLatitude.toFixed(4),
                  lon: startLongitude.toFixed(4),
                })}
                onDelete={() => {
                  setValue("startLocationId", "", { shouldDirty: true });
                  setValue("startLatitude", null, { shouldDirty: true });
                  setValue("startLongitude", null, { shouldDirty: true });
                }}
              />
            </Box>
          ) : null}

          <TextField
            required
            label={t("ads.fields.country")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(startCountry) || undefined }}
            error={Boolean(errors.startCountry)}
            helperText={errors.startCountry?.message}
            {...register("startCountry", {
              onChange: () => handleManualAddressChange("start", true),
            })}
          />
          <TextField
            label={t("ads.fields.province")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(startProvince) || undefined }}
            {...register("startProvince", {
              onChange: () => handleManualAddressChange("start", false),
            })}
          />
          <TextField
            required
            label={t("ads.fields.city")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(startCity) || undefined }}
            error={Boolean(errors.startCity)}
            helperText={errors.startCity?.message}
            {...register("startCity", {
              onChange: () => handleManualAddressChange("start", true),
            })}
          />
          <TextField
            required
            label={t("ads.fields.address")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(startAddress) || undefined }}
            error={Boolean(errors.startAddress)}
            helperText={errors.startAddress?.message}
            {...register("startAddress", {
              onChange: () => handleManualAddressChange("start", true),
            })}
          />
          <TextField
            label={t("ads.fields.startDescription")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(startDescription) || undefined }}
            {...register("startDescription", {
              onChange: () => handleManualAddressChange("start", false),
            })}
          />
        </Grid>

        <Grid item xs={12} md={6}>
          <Typography variant="subtitle2" color="text.secondary" sx={{ mb: 1 }}>
            {t("ads.fields.destinationLocation")}
          </Typography>
          {dedupedDestLocations.length > 0 ? (
            <Box sx={{ mb: 1.5 }}>
              <Stack direction="row" flexWrap="wrap" gap={0.75} sx={{ mb: 1 }}>
                {dedupedDestLocations.slice(0, 6).map((loc) => {
                  const isSelected = matchedDestLocationId === loc.id;
                  return (
                    <Chip
                      key={loc.id}
                      icon={<LocationOnRoundedIcon fontSize="small" />}
                      label={formatLocationLabel(loc) || loc.country || loc.id}
                      clickable
                      size="small"
                      color={isSelected ? "primary" : "default"}
                      variant={isSelected ? "filled" : "outlined"}
                      aria-pressed={isSelected}
                      onClick={() => applySavedLocation("dest", loc.id!)}
                    />
                  );
                })}
              </Stack>
              <FormControl fullWidth size="small">
                <InputLabel id="edit-dest-location-select-label">
                  {t("wizard.selectSavedLocation")}
                </InputLabel>
                <Select
                  labelId="edit-dest-location-select-label"
                  id="edit-dest-location-select"
                  label={t("wizard.selectSavedLocation")}
                  value={matchedDestLocationId}
                  onChange={(e) => applySavedLocation("dest", e.target.value)}
                >
                  <MenuItem value="">
                    <em>{t("wizard.enterNewLocation")}</em>
                  </MenuItem>
                  {dedupedDestLocations.map((loc) => (
                    <MenuItem key={loc.id} value={loc.id!}>
                      {[loc.city, loc.address, loc.country].filter(Boolean).join(", ")}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
            </Box>
          ) : null}

          <LocationAutocomplete
            id="edit-dest-autocomplete"
            onSelectSuggestion={(suggestion) => applyAutocompleteSuggestion("dest", suggestion)}
          />

          {hasDestCoords ? (
            <Box sx={{ mb: 1 }}>
              <Chip
                icon={<LocationOnRoundedIcon fontSize="small" />}
                size="small"
                color="primary"
                variant="outlined"
                label={t("wizard.locationCoordinatesBadge", {
                  lat: destLatitude.toFixed(4),
                  lon: destLongitude.toFixed(4),
                })}
                onDelete={() => {
                  setValue("destLocationId", "", { shouldDirty: true });
                  setValue("destLatitude", null, { shouldDirty: true });
                  setValue("destLongitude", null, { shouldDirty: true });
                }}
              />
            </Box>
          ) : null}

          <TextField
            required
            label={t("ads.fields.destCountry")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(destCountry) || undefined }}
            error={Boolean(errors.destCountry)}
            helperText={errors.destCountry?.message}
            {...register("destCountry", {
              onChange: () => handleManualAddressChange("dest", true),
            })}
          />
          <TextField
            label={t("ads.fields.destProvince")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(destProvince) || undefined }}
            {...register("destProvince", {
              onChange: () => handleManualAddressChange("dest", false),
            })}
          />
          <TextField
            required
            label={t("ads.fields.destCity")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(destCity) || undefined }}
            error={Boolean(errors.destCity)}
            helperText={errors.destCity?.message}
            {...register("destCity", {
              onChange: () => handleManualAddressChange("dest", true),
            })}
          />
          <TextField
            required
            label={t("ads.fields.destAddress")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(destAddress) || undefined }}
            error={Boolean(errors.destAddress)}
            helperText={errors.destAddress?.message}
            {...register("destAddress", {
              onChange: () => handleManualAddressChange("dest", true),
            })}
          />
          <TextField
            label={t("ads.fields.destDescription")}
            fullWidth
            size="small"
            InputLabelProps={{ shrink: Boolean(destDescription) || undefined }}
            {...register("destDescription", {
              onChange: () => handleManualAddressChange("dest", false),
            })}
          />
        </Grid>

        <Grid item xs={12} sm={4}>
          <TextField
            required
            type="number"
            label={isNeed ? t("ads.fields.personCount") : t("ads.fields.availableSeatCount")}
            inputProps={{ min: !isNeed ? minEditableSeats : 1, max: 50 }}
            fullWidth
            size="small"
            error={Boolean(errors.count)}
            helperText={
              errors.count?.message ??
              (!isNeed && occupiedSeats > 0
                ? t("ads.fields.occupiedSeatsMinHint", {
                    count: occupiedSeats,
                    min: minEditableSeats,
                  })
                : undefined)
            }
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
          <LocalizationProvider dateAdapter={AdapterDateFns} adapterLocale={dateLocale}>
            <DateTimePicker
              label={t("ads.fields.startAt")}
              value={startAtDate}
              onChange={(newValue) => {
                const formatted =
                  newValue && !Number.isNaN(newValue.getTime())
                    ? toDateTimeLocalValue(newValue.toISOString())
                    : "";
                setValue("startAt", formatted, { shouldDirty: true, shouldValidate: true });
              }}
              slotProps={{
                textField: {
                  required: true,
                  fullWidth: true,
                  size: "small",
                  error: Boolean(errors.startAt),
                  helperText: errors.startAt?.message,
                },
              }}
            />
          </LocalizationProvider>
        </Grid>
        <Grid item xs={12}>
          <DepartureTimePresets
            value={startAtDate}
            onSelect={(nextDate) =>
              setValue("startAt", toDateTimeLocalValue(nextDate.toISOString()), {
                shouldDirty: true,
                shouldValidate: true,
              })
            }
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
              <PaymentMethodFields
                acceptedPaymentMethods={acceptedPaymentMethods}
                paymentInstructions={paymentInstructions}
                price={priceValue}
                methodsError={errors.acceptedPaymentMethods?.message}
                instructionsError={errors.paymentInstructions?.message}
                onChange={(next) => {
                  setValue("acceptedPaymentMethods", next.acceptedPaymentMethods, {
                    shouldDirty: true,
                    shouldValidate: true,
                  });
                  setValue("paymentInstructions", next.paymentInstructions, {
                    shouldDirty: true,
                    shouldValidate: true,
                  });
                }}
              />
            </Grid>
            <Grid item xs={12}>
              <InstantBookFields
                value={{
                  instantBookEnabled,
                  instantBookVerifiedOnly,
                  instantBookExcludeRecentNoShows,
                  instantBookMinRating,
                }}
                onChange={(next) => {
                  setValue("instantBookEnabled", next.instantBookEnabled, { shouldDirty: true });
                  setValue("instantBookVerifiedOnly", next.instantBookVerifiedOnly, {
                    shouldDirty: true,
                  });
                  setValue(
                    "instantBookExcludeRecentNoShows",
                    next.instantBookExcludeRecentNoShows,
                    { shouldDirty: true }
                  );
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
                bookedStopIds={bookedStopIds}
                listError={stopListError}
                onChange={(nextStops) =>
                  setValue("stopLocations", nextStops, { shouldDirty: true, shouldValidate: true })
                }
              />
            </Grid>
            {savedVehicles.length > 0 ? (
              <Grid item xs={12}>
                <FormControl fullWidth size="small">
                  <InputLabel id="edit-saved-vehicle-select-label">
                    {t("wizard.selectSavedVehicle")}
                  </InputLabel>
                  <Select
                    labelId="edit-saved-vehicle-select-label"
                    id="edit-saved-vehicle-select"
                    label={t("wizard.selectSavedVehicle")}
                    value={matchedVehicleId}
                    onChange={(e) => applySavedVehicle(e.target.value)}
                  >
                    <MenuItem value="">
                      <em>{t("wizard.enterNewVehicle")}</em>
                    </MenuItem>
                    {savedVehicles
                      .filter((v) => Boolean(v.id))
                      .map((v) => (
                        <MenuItem key={v.id} value={v.id!}>
                          {formatVehicleTitle(v) || t("common.vehicle")} ({v.number})
                        </MenuItem>
                      ))}
                  </Select>
                </FormControl>
              </Grid>
            ) : null}
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleMake")}
                fullWidth
                size="small"
                InputLabelProps={{ shrink: Boolean(vehicleMake) || undefined }}
                {...register("vehicleMake", { onChange: handleManualVehicleChange })}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleModel")}
                fullWidth
                size="small"
                InputLabelProps={{ shrink: Boolean(vehicleModel) || undefined }}
                {...register("vehicleModel", { onChange: handleManualVehicleChange })}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
              <TextField
                label={t("ads.fields.vehicleColor")}
                fullWidth
                size="small"
                InputLabelProps={{ shrink: Boolean(vehicleColor) || undefined }}
                inputProps={{ maxLength: 64 }}
                error={Boolean(errors.vehicleColor)}
                helperText={errors.vehicleColor?.message}
                {...register("vehicleColor", { onChange: handleManualVehicleChange })}
              />
            </Grid>
            <Grid item xs={12} sm={3}>
              <TextField
                required
                label={t("ads.fields.vehicleNumber")}
                fullWidth
                size="small"
                InputLabelProps={{ shrink: Boolean(vehicleNumber) || undefined }}
                error={Boolean(errors.vehicleNumber)}
                helperText={errors.vehicleNumber?.message}
                {...register("vehicleNumber", { onChange: handleManualVehicleChange })}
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
