import type { CreateUpdateLocationModel } from "../api/types";
import type { LocationDraft } from "./adWizardTypes";
import { ILocationValidationProps } from "./ILocationValidationProps";

export interface ILocationCreateEditProps {
  location: LocationDraft;
  setLocation: (location: LocationDraft) => void;
  locationErrors: ILocationValidationProps;
  savedLocations?: CreateUpdateLocationModel[];
  selectedLocationId?: string;
  onSelectSavedLocation?: (locationId: string) => void;
  saveToProfile?: boolean;
  onSaveToProfileChange?: (save: boolean) => void;
}
