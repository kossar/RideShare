import {
  Box,
  Checkbox,
  FormControl,
  FormControlLabel,
  InputLabel,
  MenuItem,
  Select,
  TextField,
  Typography,
} from "@mui/material";
import { useTranslation } from "react-i18next";
import { formatVehicleTitle } from "../helpers/adWizardHelpers";
import { IVehicleCreateEditProps } from "../types/IVehicleCreateEditProps";

const VehicleCreateEdit = (props: IVehicleCreateEditProps) => {
  const { t } = useTranslation();
  const savedVehicles = props.savedVehicles ?? [];

  return (
    <Box
      component="form"
      autoComplete="off"
      px={2}
      sx={{
        "& .MuiTextField-root": { my: 1 },
      }}
    >
      {savedVehicles.length > 0 && props.onSelectSavedVehicle ? (
        <FormControl fullWidth size="small" sx={{ mb: 2 }}>
          <InputLabel id="saved-vehicle-select-label">{t("wizard.selectSavedVehicle")}</InputLabel>
          <Select
            labelId="saved-vehicle-select-label"
            id="saved-vehicle-select"
            label={t("wizard.selectSavedVehicle")}
            value={props.selectedVehicleId ?? ""}
            onChange={(e) => props.onSelectSavedVehicle?.(e.target.value)}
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
      ) : null}

      <Typography variant="caption" component="p">
        {t("common.requiredFieldsNote")}
      </Typography>
      <TextField
        id="make"
        label={t("ads.fields.vehicleMakeShort")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.make ?? ""}
        onChange={(e) => props.setVehicle({ ...props.vehicle, make: e.target.value })}
      />
      <TextField
        id="model"
        label={t("ads.fields.vehicleModelShort")}
        type="text"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.model ?? ""}
        onChange={(e) => props.setVehicle({ ...props.vehicle, model: e.target.value })}
      />
      <TextField
        id="vehicle-color"
        label={t("ads.fields.vehicleColor")}
        type="text"
        error={Boolean(props.vehicleErrors.colorError)}
        helperText={props.vehicleErrors.colorError ? props.vehicleErrors.colorErrorText : undefined}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        inputProps={{ maxLength: 64 }}
        value={props.vehicle.color ?? ""}
        onChange={(e) => props.setVehicle({ ...props.vehicle, color: e.target.value })}
      />
      <TextField
        id="vehicle-default-seats"
        label={t("ads.fields.vehicleDefaultSeats")}
        type="number"
        error={Boolean(props.vehicleErrors.defaultSeatCountError)}
        helperText={
          props.vehicleErrors.defaultSeatCountError
            ? props.vehicleErrors.defaultSeatCountErrorText
            : undefined
        }
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        inputProps={{ min: 1, max: 50, step: 1 }}
        value={props.vehicle.defaultSeatCount ?? ""}
        onChange={(e) => {
          const raw = e.target.value;
          props.setVehicle({
            ...props.vehicle,
            defaultSeatCount: raw === "" ? null : Number(raw),
          });
        }}
      />
      <TextField
        required
        id="car-number"
        label={t("ads.fields.vehicleNumberShort")}
        type="text"
        error={props.vehicleErrors.numberError}
        helperText={
          props.vehicleErrors.numberError
            ? props.vehicleErrors.numberErrorText || t("validation.vehicleNumberRequired")
            : undefined
        }
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.number ?? ""}
        onChange={(e) => props.setVehicle({ ...props.vehicle, number: e.target.value })}
      />
      {!props.selectedVehicleId && props.onSaveToProfileChange ? (
        <FormControlLabel
          sx={{ mt: 1 }}
          control={
            <Checkbox
              checked={Boolean(props.saveToProfile)}
              onChange={(e) => props.onSaveToProfileChange?.(e.target.checked)}
            />
          }
          label={t("wizard.saveVehicleToProfile")}
        />
      ) : null}
    </Box>
  );
};

export default VehicleCreateEdit;
