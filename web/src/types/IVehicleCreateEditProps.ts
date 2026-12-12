import type { VehicleModel } from "../api/types";
import type { VehicleDraft } from "./adWizardTypes";
import { IVehicleValidationProps } from "./IVehicleValidationProps";

export interface IVehicleCreateEditProps {
  vehicle: VehicleDraft;
  setVehicle: (vehicle: VehicleDraft) => void;
  vehicleErrors: IVehicleValidationProps;
  savedVehicles?: VehicleModel[];
  selectedVehicleId?: string;
  onSelectSavedVehicle?: (vehicleId: string) => void;
  saveToProfile?: boolean;
  onSaveToProfileChange?: (save: boolean) => void;
}
