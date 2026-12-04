import { ILocation } from "../dto/ILocation";
import { ITransportNeed } from "../dto/ITransportNeed";
import { ITransportOffer } from "../dto/ITransportOffer";
import { IVehicle } from "../dto/IVehicle";
import { ILocationValidationProps } from "../types/ILocationValidationProps";
import { ITransportNeedValidationProps } from "../types/ITransportNeedValidationProps";
import { ITransportOfferValidationProps } from "../types/ITransportOfferValidationProps";
import { IVehicleValidationProps } from "../types/IVehicleValidationProps";
import {
  createLocationSchema,
  createTransportNeedSchema,
  createTransportOfferSchema,
  createVehicleSchema,
} from "../validation/schemas";
import { ValidationInitializer } from "./ValidationInitializer";

export const locationValidation = (location: ILocation): ILocationValidationProps => {
  const state = ValidationInitializer.initialLocationValidationState();
  const result = createLocationSchema().safeParse({
    country: location.country ?? "Estonia",
    province: location.province,
    city: location.city ?? "",
    address: location.address ?? "",
    description: location.description,
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.cityError = Boolean(fields.city?.length);
    state.addressError = Boolean(fields.address?.length);
    state.anyError = state.cityError || state.addressError;
  }

  return state;
};

export const transportNeedValidation = (
  transportNeed: ITransportNeed
): ITransportNeedValidationProps => {
  const state = ValidationInitializer.initialTransportNeedValidationState();
  const result = createTransportNeedSchema().safeParse({
    personCount: transportNeed.personCount,
    price: transportNeed.price ?? 0,
    startAt: transportNeed.startAt,
    description: transportNeed.description,
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.personCountError = Boolean(fields.personCount?.length);
    state.startAtError = Boolean(fields.startAt?.length);
    state.anyError = state.personCountError || state.startAtError;
  }

  return state;
};

export const transportOfferValidation = (
  transportOffer: ITransportOffer
): ITransportOfferValidationProps => {
  const state = ValidationInitializer.initialTransportOfferValidationState();
  const result = createTransportOfferSchema().safeParse({
    availableSeatCount: transportOffer.availableSeatCount,
    price: transportOffer.price ?? 0,
    startAt: transportOffer.startAt,
    description: transportOffer.description,
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.availableSeatCountError = Boolean(fields.availableSeatCount?.length);
    state.startAtError = Boolean(fields.startAt?.length);
    state.anyError = state.availableSeatCountError || state.startAtError;
  }

  return state;
};

export const vehicleValidation = (vehicle: IVehicle): IVehicleValidationProps => {
  const state = ValidationInitializer.initialVehicleValidationState();
  const result = createVehicleSchema().safeParse({
    make: vehicle.make,
    model: vehicle.model,
    number: vehicle.number ?? "",
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.numberError = Boolean(fields.number?.length);
    state.anyError = state.numberError;
  }

  return state;
};
