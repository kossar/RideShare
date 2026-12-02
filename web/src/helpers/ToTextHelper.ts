import { ILocation } from "../dto/ILocation";
import { IVehicle } from "../dto/IVehicle";
import { format } from "date-fns";

export class ToTextHelper {
  static locationToText = (location: ILocation): string => {
    return [location.address, location.city, location.province, location.country]
      .filter((part): part is string => Boolean(part && part.trim()))
      .join(", ");
  };

  static vehicleToText = (vehicle: IVehicle): string => {
    return [vehicle.number, vehicle.make, vehicle.model]
      .filter((part): part is string => Boolean(part && part.trim()))
      .join(" ");
  };

  static dateToText = (date: Date | string | null | undefined): string => {
    if (!date) {
      return "";
    }
    return format(new Date(date), "dd.MM.yyyy HH:mm");
  };
}
