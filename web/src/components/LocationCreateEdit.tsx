import LocationOnRoundedIcon from "@mui/icons-material/LocationOnRounded";
import {
  Alert,
  Box,
  Checkbox,
  Chip,
  FormControl,
  FormControlLabel,
  InputLabel,
  MenuItem,
  Select,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import type { GeocodeSuggestionModel } from "../api/types";
import { deduplicateSavedLocations, formatLocationLabel } from "../helpers/adWizardHelpers";
import { ILocationCreateEditProps } from "../types/ILocationCreateEditProps";
import LocationAutocomplete from "./LocationAutocomplete";

const LocationCreateEdit = (props: ILocationCreateEditProps) => {
  const { t } = useTranslation();
  const savedLocations = deduplicateSavedLocations(
    props.savedLocations ?? [],
    props.selectedLocationId
  );

  const handleSuggestion = (suggestion: GeocodeSuggestionModel) => {
    props.setLocation({
      ...props.location,
      country: suggestion.country || props.location.country || t("common.defaultCountry"),
      province: suggestion.province ?? "",
      city: suggestion.city || props.location.city,
      address: suggestion.address || props.location.address,
      latitude: suggestion.latitude ?? null,
      longitude: suggestion.longitude ?? null,
    });
  };

  const hasCoordinates =
    typeof props.location.latitude === "number" && typeof props.location.longitude === "number";

  return (
    <Box
      component="form"
      autoComplete="off"
      px={2}
      sx={{
        "& .MuiTextField-root": { my: 1 },
      }}
    >
      {savedLocations.length > 0 && props.onSelectSavedLocation ? (
        <Box sx={{ mb: 2 }}>
          <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 0.75 }}>
            {t("wizard.quickPickSavedLocations")}
          </Typography>
          <Stack direction="row" flexWrap="wrap" gap={1} sx={{ mb: 1.5 }}>
            {savedLocations.slice(0, 6).map((loc) => {
              const isSelected = props.selectedLocationId === loc.id;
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
                  onClick={() => props.onSelectSavedLocation?.(loc.id!)}
                />
              );
            })}
          </Stack>
          <FormControl fullWidth size="small">
            <InputLabel id="saved-location-select-label">
              {t("wizard.selectSavedLocation")}
            </InputLabel>
            <Select
              labelId="saved-location-select-label"
              id="saved-location-select"
              label={t("wizard.selectSavedLocation")}
              value={props.selectedLocationId ?? ""}
              onChange={(e) => props.onSelectSavedLocation?.(e.target.value)}
            >
              <MenuItem value="">
                <em>{t("wizard.enterNewLocation")}</em>
              </MenuItem>
              {savedLocations.map((loc) => (
                <MenuItem key={loc.id} value={loc.id!}>
                  {[loc.city, loc.address, loc.country].filter(Boolean).join(", ")}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
        </Box>
      ) : null}

      <LocationAutocomplete onSelectSuggestion={handleSuggestion} />

      {hasCoordinates ? (
        <Box sx={{ mb: 1.5 }}>
          <Chip
            icon={<LocationOnRoundedIcon fontSize="small" />}
            size="small"
            color="primary"
            variant="outlined"
            label={t("wizard.locationCoordinatesBadge", {
              lat: props.location.latitude!.toFixed(4),
              lon: props.location.longitude!.toFixed(4),
            })}
            onDelete={() =>
              props.setLocation({
                ...props.location,
                latitude: null,
                longitude: null,
              })
            }
          />
        </Box>
      ) : null}

      <Typography variant="caption" component="p">
        {t("common.requiredFieldsNote")}
      </Typography>
      {props.locationErrors.sameAsStartError ? (
        <Alert severity="error" sx={{ my: 1.5 }}>
          {t("validation.destinationMatchesStart")}
        </Alert>
      ) : null}
      {props.locationErrors.coordinatesError && props.locationErrors.coordinatesErrorText ? (
        <Typography variant="caption" color="error" component="p" sx={{ mt: 0.5 }}>
          {props.locationErrors.coordinatesErrorText}
        </Typography>
      ) : null}
      <TextField
        id="country"
        label={t("ads.fields.country")}
        error={Boolean(props.locationErrors.countryError)}
        helperText={
          props.locationErrors.countryError
            ? props.locationErrors.countryErrorText
            : t("wizard.countryHelperText")
        }
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.country ?? ""}
        onChange={(e) =>
          props.setLocation({
            ...props.location,
            country: e.target.value,
            latitude: null,
            longitude: null,
          })
        }
      />
      <TextField
        id="Province"
        label={t("ads.fields.province")}
        type="text"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.province ?? ""}
        onChange={(e) => props.setLocation({ ...props.location, province: e.target.value })}
      />
      <TextField
        required
        id="city"
        label={t("ads.fields.city")}
        type="text"
        error={props.locationErrors.cityError}
        helperText={
          props.locationErrors.cityError
            ? props.locationErrors.cityErrorText || t("validation.cityRequired")
            : undefined
        }
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.city ?? ""}
        onChange={(e) =>
          props.setLocation({
            ...props.location,
            city: e.target.value,
            latitude: null,
            longitude: null,
          })
        }
      />
      <TextField
        required
        id="address"
        label={t("ads.fields.address")}
        type="text"
        error={props.locationErrors.addressError}
        helperText={
          props.locationErrors.addressError
            ? props.locationErrors.addressErrorText || t("validation.addressRequired")
            : undefined
        }
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.address ?? ""}
        onChange={(e) =>
          props.setLocation({
            ...props.location,
            address: e.target.value,
            latitude: null,
            longitude: null,
          })
        }
      />
      <TextField
        id="description"
        label={t("ads.fields.description")}
        type="text"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.description ?? ""}
        onChange={(e) => props.setLocation({ ...props.location, description: e.target.value })}
      />
      {!props.selectedLocationId && props.onSaveToProfileChange ? (
        <FormControlLabel
          sx={{ mt: 1 }}
          control={
            <Checkbox
              checked={Boolean(props.saveToProfile)}
              onChange={(e) => props.onSaveToProfileChange?.(e.target.checked)}
            />
          }
          label={t("wizard.saveLocationToProfile")}
        />
      ) : null}
    </Box>
  );
};

export default LocationCreateEdit;
