import type { VehicleModel } from "../api/types";
import { IVehicle } from "../dto/IVehicle";
import { IVehicleValidationProps } from "./IVehicleValidationProps";

export interface IVehicleCreateEditProps {
  vehicle: IVehicle;
  setVehicle: (vehicle: IVehicle) => void;
  vehicleErrors: IVehicleValidationProps;
  savedVehicles?: VehicleModel[];
  selectedVehicleId?: string;
  onSelectSavedVehicle?: (vehicleId: string) => void;
}
