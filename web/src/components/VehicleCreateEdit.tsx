import {
  Box,
  FormControl,
  InputLabel,
  MenuItem,
  Select,
  TextField,
  Typography,
} from "@mui/material";
import { IVehicleCreateEditProps } from "../types/IVehicleCreateEditProps";

const VehicleCreateEdit = (props: IVehicleCreateEditProps) => {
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
          <InputLabel id="saved-vehicle-select-label">Vali salvestatud sõiduk</InputLabel>
          <Select
            labelId="saved-vehicle-select-label"
            id="saved-vehicle-select"
            label="Vali salvestatud sõiduk"
            value={props.selectedVehicleId ?? ""}
            onChange={(e) => props.onSelectSavedVehicle?.(e.target.value)}
          >
            <MenuItem value="">
              <em>Sisesta uus sõiduk</em>
            </MenuItem>
            {savedVehicles
              .filter((v) => Boolean(v.id))
              .map((v) => (
                <MenuItem key={v.id} value={v.id!}>
                  {[v.make, v.model].filter(Boolean).join(" ") || "Sõiduk"} ({v.number})
                </MenuItem>
              ))}
          </Select>
        </FormControl>
      ) : null}

      <Typography variant="caption" component={"p"}>
        Tärniga tähistatud väljad on kohustuslikud.
      </Typography>
      <TextField
        required
        id="make"
        label="Mark"
        aria-describedby="Auto mark"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.make}
        onChange={(e) => props.setVehicle({ ...props.vehicle, make: e.target.value })}
      />
      <TextField
        id="model"
        label="Mudel"
        type="text"
        autoComplete="current-model"
        aria-describedby="Auto mudel"
        variant="standard"
        fullWidth
        sx={{ my: 1 }}
        value={props.vehicle.model}
        onChange={(e) => props.setVehicle({ ...props.vehicle, model: e.target.value })}
      />
      <TextField
        required
        id="car-number"
        label="Reg number"
        type="text"
        error={props.vehicleErrors.numberError}
        aria-errormessage={props.vehicleErrors.numberErrorText}
        helperText={props.vehicleErrors.numberError ? props.vehicleErrors.numberErrorText : null}
        autoComplete="current-regNr"
        aria-describedby="Auto registreerimise number"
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
