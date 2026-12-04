import type { CreateUpdateLocationModel } from "../api/types";
import { ILocation } from "../dto/ILocation";
import { ILocationValidationProps } from "./ILocationValidationProps";

export interface ILocationCreateEditProps {
  location: ILocation;
  setLocation: (location: ILocation) => void;
  locationErrors: ILocationValidationProps;
  savedLocations?: CreateUpdateLocationModel[];
  selectedLocationId?: string;
  onSelectSavedLocation?: (locationId: string) => void;
}
