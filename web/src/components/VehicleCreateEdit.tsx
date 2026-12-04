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
                  {[v.make, v.model].filter(Boolean).join(" ") || t("common.vehicle")} ({v.number})
                </MenuItem>
              ))}
          </Select>
        </FormControl>
      ) : null}

      <Typography variant="caption" component={"p"}>
        {t("common.requiredFieldsNote")}
      </Typography>
      <TextField
        required
        id="make"
        label={t("ads.fields.vehicleMakeShort")}
        aria-describedby={t("ads.fields.vehicleMake")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.make}
        onChange={(e) => props.setVehicle({ ...props.vehicle, make: e.target.value })}
      />
      <TextField
        id="model"
        label={t("ads.fields.vehicleModelShort")}
        type="text"
        autoComplete="current-model"
        aria-describedby={t("ads.fields.vehicleModel")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.model}
        onChange={(e) => props.setVehicle({ ...props.vehicle, model: e.target.value })}
      />
      <TextField
        required
        id="car-number"
        label={t("ads.fields.vehicleNumberShort")}
        type="text"
        error={props.vehicleErrors.numberError}
        aria-errormessage={
          props.vehicleErrors.numberError ? t("validation.vehicleNumberRequired") : undefined
        }
        helperText={props.vehicleErrors.numberError ? t("validation.vehicleNumberRequired") : null}
        autoComplete="current-regNr"
        aria-describedby={t("ads.fields.vehicleNumber")}
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.number}
        onChange={(e) => props.setVehicle({ ...props.vehicle, number: e.target.value })}
      />
    </Box>
  );
};

export default VehicleCreateEdit;
