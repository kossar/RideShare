import type { TFunction } from "i18next";
import { z } from "zod";
import i18n from "../i18n";

const PASSWORD_REGEX = /^(?=.*\d)(?=.*[a-z])(?=.*[A-Z]).{8,}$/;

const defaultT: TFunction = i18n.t.bind(i18n);

export function createLoginSchema(t: TFunction = defaultT) {
  return z.object({
    email: z
      .string()
      .trim()
      .min(1, t("validation.emailRequired"))
      .email(t("validation.emailInvalid")),
    password: z.string().min(1, t("validation.passwordRequired")),
  });
}

export const loginSchema = createLoginSchema();

export type LoginFormValues = z.infer<ReturnType<typeof createLoginSchema>>;

export function createRegisterSchema(t: TFunction = defaultT) {
  return z
    .object({
      firstname: z.string().trim().min(2, t("validation.firstNameMin")),
      lastname: z.string().trim().min(2, t("validation.lastNameMin")),
      phoneNumber: z.string().trim().min(2, t("validation.phoneRequired")),
      email: z.string().trim().email(t("validation.emailInvalid")),
      password: z.string().regex(PASSWORD_REGEX, t("validation.passwordComplexity")),
      passwordConfirmation: z.string().min(1, t("validation.passwordConfirmationRequired")),
    })
    .refine((data) => data.password === data.passwordConfirmation, {
      message: t("validation.passwordsDoNotMatch"),
      path: ["passwordConfirmation"],
    });
}

export const registerSchema = createRegisterSchema();

export type RegisterFormValues = z.infer<ReturnType<typeof createRegisterSchema>>;

export function createProfileSchema(t: TFunction = defaultT) {
  return z.object({
    firstName: z.string().trim().min(1, t("validation.firstNameRequired")).max(128),
    lastName: z.string().trim().min(1, t("validation.lastNameRequired")).max(128),
    email: z.string().trim().email(t("validation.emailInvalid")).max(128),
    phoneNumber: z.string().trim().max(64, t("validation.phoneTooLong")).optional(),
  });
}

export const profileSchema = createProfileSchema();

export type ProfileFormValues = z.infer<ReturnType<typeof createProfileSchema>>;

export function createChangePasswordSchema(t: TFunction = defaultT) {
  return z
    .object({
      currentPassword: z.string().min(1, t("validation.currentPasswordRequired")),
      newPassword: z.string().regex(PASSWORD_REGEX, t("validation.passwordComplexity")),
      confirmNewPassword: z.string().min(1, t("validation.passwordConfirmationRequired")),
    })
    .refine((data) => data.newPassword === data.confirmNewPassword, {
      message: t("validation.passwordsDoNotMatch"),
      path: ["confirmNewPassword"],
    })
    .refine((data) => data.newPassword !== data.currentPassword, {
      message: t("validation.newPasswordMustDiffer"),
      path: ["newPassword"],
    });
}

export type ChangePasswordFormValues = z.infer<ReturnType<typeof createChangePasswordSchema>>;

export function createLocationSchema(t: TFunction = defaultT) {
  return z
    .object({
      country: z.string().trim().min(1, t("validation.countryRequired")).max(128),
      province: z.string().max(128).nullable().optional(),
      city: z.string().trim().min(1, t("validation.cityRequired")).max(128),
      address: z.string().trim().min(1, t("validation.addressRequired")).max(256),
      description: z.string().max(512).nullable().optional(),
      latitude: z
        .number()
        .min(-90, t("validation.latitudeRange"))
        .max(90, t("validation.latitudeRange"))
        .nullable()
        .optional(),
      longitude: z
        .number()
        .min(-180, t("validation.longitudeRange"))
        .max(180, t("validation.longitudeRange"))
        .nullable()
        .optional(),
    })
    .refine((data) => (data.latitude == null) === (data.longitude == null), {
      message: t("validation.coordinatesPairRequired"),
      path: ["latitude"],
    });
}

export const locationSchema = createLocationSchema();

export function createVehicleSchema(t: TFunction = defaultT) {
  return z.object({
    make: z.string().max(128).nullable().optional(),
    model: z.string().max(128).nullable().optional(),
    number: z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
  });
}

export const vehicleSchema = createVehicleSchema();

export function createTransportNeedSchema(t: TFunction = defaultT) {
  return z.object({
    personCount: z.number().int().min(1, t("validation.personCountMin")).max(50),
    price: z.number().min(0, t("validation.priceNonNegative")),
    startAt: z
      .date({ message: t("validation.startAtRequired") })
      .refine((d) => d > new Date(), t("validation.startAtFuture")),
    description: z.string().max(512).nullable().optional(),
  });
}

export const transportNeedSchema = createTransportNeedSchema();

export function createTransportOfferSchema(t: TFunction = defaultT) {
  return z.object({
    availableSeatCount: z.number().int().min(1, t("validation.availableSeatsMin")).max(50),
    price: z.number().min(0, t("validation.priceNonNegative")),
    startAt: z
      .date({ message: t("validation.startAtRequired") })
      .refine((d) => d > new Date(), t("validation.startAtFuture")),
    description: z.string().max(512).nullable().optional(),
  });
}

export const transportOfferSchema = createTransportOfferSchema();
