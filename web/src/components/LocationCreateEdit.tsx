import {
  Box,
  FormControl,
  InputLabel,
  MenuItem,
  Select,
  TextField,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import { ILocationCreateEditProps } from "../types/ILocationCreateEditProps";

const LocationCreateEdit = (props: ILocationCreateEditProps) => {
  const { t } = useTranslation();
  const savedLocations = props.savedLocations ?? [];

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
        <FormControl fullWidth size="small" sx={{ mb: 2 }}>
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
            {savedLocations
              .filter((loc) => Boolean(loc.id))
              .map((loc) => (
                <MenuItem key={loc.id} value={loc.id!}>
                  {[loc.city, loc.address, loc.country].filter(Boolean).join(", ")}
                </MenuItem>
              ))}
          </Select>
        </FormControl>
      ) : null}

      <Typography variant="caption" component={"p"}>
        {t("common.requiredFieldsNote")}
      </Typography>
      <TextField
        id="country"
        label={t("ads.fields.country")}
        helperText={t("wizard.countryHelperText")}
        aria-describedby={t("ads.fields.country")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.country}
        onChange={(e) => props.setLocation({ ...props.location, country: e.target.value })}
      />
      <TextField
        id="Province"
        label={t("ads.fields.province")}
        type="text"
        autoComplete="current-province"
        aria-describedby={t("ads.fields.province")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.province}
        onChange={(e) => props.setLocation({ ...props.location, province: e.target.value })}
      />
      <TextField
        required
        id="city"
        label={t("ads.fields.city")}
        type="text"
        error={props.locationErrors.cityError}
        aria-errormessage={
          props.locationErrors.cityError ? t("validation.cityRequired") : undefined
        }
        helperText={props.locationErrors.cityError ? t("validation.cityRequired") : null}
        autoComplete="current-city"
        aria-describedby={t("ads.fields.city")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.city}
        onChange={(e) => props.setLocation({ ...props.location, city: e.target.value })}
      />
      <TextField
        required
        id="address"
        label={t("ads.fields.address")}
        type="text"
        error={props.locationErrors.addressError}
        aria-errormessage={
          props.locationErrors.addressError ? t("validation.addressRequired") : undefined
        }
        helperText={props.locationErrors.addressError ? t("validation.addressRequired") : null}
        autoComplete="current-address"
        aria-describedby={t("ads.fields.address")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.address}
        onChange={(e) => props.setLocation({ ...props.location, address: e.target.value })}
      />
      <TextField
        id="description"
        label={t("ads.fields.description")}
        type="text"
        autoComplete="current-description"
        aria-describedby={t("ads.fields.description")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.location.description}
        onChange={(e) => props.setLocation({ ...props.location, description: e.target.value })}
      />
    </Box>
  );
};

export default LocationCreateEdit;
