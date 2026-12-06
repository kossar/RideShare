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
    country: location.country?.trim() || "Estonia",
    province: location.province,
    city: location.city ?? "",
    address: location.address ?? "",
    description: location.description,
    latitude: location.latitude ?? null,
    longitude: location.longitude ?? null,
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.countryError = Boolean(fields.country?.length);
    if (fields.country?.[0]) {
      state.countryErrorText = fields.country[0];
    }
    state.cityError = Boolean(fields.city?.length);
    if (fields.city?.[0]) {
      state.cityErrorText = fields.city[0];
    }
    state.addressError = Boolean(fields.address?.length);
    if (fields.address?.[0]) {
      state.addressErrorText = fields.address[0];
    }
    const coordMsg = fields.latitude?.[0] ?? fields.longitude?.[0];
    state.coordinatesError = Boolean(coordMsg);
    if (coordMsg) {
      state.coordinatesErrorText = coordMsg;
    }
    state.anyError =
      state.countryError || state.cityError || state.addressError || state.coordinatesError;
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
    if (fields.personCount?.[0]) {
      state.personCountErrorText = fields.personCount[0];
    }
    state.priceError = Boolean(fields.price?.length);
    if (fields.price?.[0]) {
      state.priceErrorText = fields.price[0];
    }
    state.startAtError = Boolean(fields.startAt?.length);
    if (fields.startAt?.[0]) {
      state.startAtErrorText = fields.startAt[0];
    }
    state.anyError = state.personCountError || state.priceError || state.startAtError;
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
    if (fields.availableSeatCount?.[0]) {
      state.availableSeatCountErrorText = fields.availableSeatCount[0];
    }
    state.priceError = Boolean(fields.price?.length);
    if (fields.price?.[0]) {
      state.priceErrorText = fields.price[0];
    }
    state.startAtError = Boolean(fields.startAt?.length);
    if (fields.startAt?.[0]) {
      state.startAtErrorText = fields.startAt[0];
    }
    state.anyError = state.availableSeatCountError || state.priceError || state.startAtError;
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
    if (fields.number?.[0]) {
      state.numberErrorText = fields.number[0];
    }
    state.anyError = state.numberError;
  }

  return state;
};
