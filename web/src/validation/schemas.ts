import type { TFunction } from "i18next";
import { z } from "zod";
import type { ReportCategory } from "../api/types";
import { areWizardLocationsIdentical } from "../helpers/adWizardHelpers";
import { validateBookedStopsIntegrity } from "../helpers/multiStopHelpers";
import { ValidationInitializer } from "../helpers/ValidationInitializer";
import i18n from "../i18n";
import type {
  LocationDraft,
  StopLocationDraft,
  TransportNeedDraft,
  TransportOfferDraft,
  VehicleDraft,
} from "../types/adWizardTypes";
import type { ILocationValidationProps } from "../types/ILocationValidationProps";
import type { ITransportNeedValidationProps } from "../types/ITransportNeedValidationProps";
import type { ITransportOfferValidationProps } from "../types/ITransportOfferValidationProps";
import type { IVehicleValidationProps } from "../types/IVehicleValidationProps";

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
      firstName: z.string().trim().min(2, t("validation.firstNameMin")),
      lastName: z.string().trim().min(2, t("validation.lastNameMin")),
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

export function createProfileSchema(t: TFunction = defaultT, currentEmail?: string) {
  return z
    .object({
      firstName: z.string().trim().min(1, t("validation.firstNameRequired")).max(128),
      lastName: z.string().trim().min(1, t("validation.lastNameRequired")).max(128),
      email: z.string().trim().email(t("validation.emailInvalid")).max(128),
      currentPassword: z.string().max(128).optional(),
      phoneNumber: z.string().trim().max(64, t("validation.phoneTooLong")).optional(),
      preferredLocale: z.enum(["", "et", "en-GB", "uk", "ru"]).optional(),
      bio: z.string().trim().max(300, t("validation.bioTooLong")).optional(),
      chattiness: z.enum(["", "Quiet", "Moderate", "Chatty"]).optional(),
      musicPreference: z.enum(["", "NoMusic", "DriversChoice", "OpenToRequests"]).optional(),
      spokenLanguages: z.array(z.string()).max(10, t("validation.spokenLanguagesMax")).optional(),
    })
    .superRefine((data, ctx) => {
      if (
        currentEmail &&
        data.email.trim().toLowerCase() !== currentEmail.trim().toLowerCase() &&
        !data.currentPassword?.trim()
      ) {
        ctx.addIssue({
          code: "custom",
          message: t("validation.currentPasswordRequiredForEmailChange"),
          path: ["currentPassword"],
        });
      }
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

export function createForgotPasswordSchema(t: TFunction = defaultT) {
  return z.object({
    email: z
      .string()
      .trim()
      .min(1, t("validation.emailRequired"))
      .email(t("validation.emailInvalid"))
      .max(128),
  });
}

export type ForgotPasswordFormValues = z.infer<ReturnType<typeof createForgotPasswordSchema>>;

export function createResetPasswordSchema(t: TFunction = defaultT) {
  return z
    .object({
      email: z
        .string()
        .trim()
        .min(1, t("validation.emailRequired"))
        .email(t("validation.emailInvalid"))
        .max(128),
      token: z.string().trim().min(1, t("validation.resetTokenRequired")).max(1024),
      newPassword: z.string().regex(PASSWORD_REGEX, t("validation.passwordComplexity")).max(128),
      confirmNewPassword: z.string().min(1, t("validation.passwordConfirmationRequired")),
    })
    .refine((data) => data.newPassword === data.confirmNewPassword, {
      message: t("validation.passwordsDoNotMatch"),
      path: ["confirmNewPassword"],
    });
}

export type ResetPasswordFormValues = z.infer<ReturnType<typeof createResetPasswordSchema>>;

export function createConfirmEmailSchema(t: TFunction = defaultT) {
  return z.object({
    email: z
      .string()
      .trim()
      .min(1, t("validation.emailRequired"))
      .email(t("validation.emailInvalid"))
      .max(128),
    token: z.string().trim().min(1, t("validation.confirmEmailTokenRequired")).max(1024),
  });
}

export type ConfirmEmailFormValues = z.infer<ReturnType<typeof createConfirmEmailSchema>>;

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

export type LocationFormValues = z.infer<ReturnType<typeof createLocationSchema>>;

export function createVehicleSchema(t: TFunction = defaultT) {
  return z.object({
    make: z.string().max(128).nullable().optional(),
    model: z.string().max(128).nullable().optional(),
    color: z.string().trim().max(64, t("validation.vehicleColorMax")).nullable().optional(),
    defaultSeatCount: z
      .number({ message: t("validation.seatCountNumber") })
      .int()
      .min(1, t("validation.vehicleDefaultSeatsRange"))
      .max(50, t("validation.vehicleDefaultSeatsRange"))
      .nullable()
      .optional(),
    number: z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
  });
}

export const vehicleSchema = createVehicleSchema();

export type VehicleFormValues = z.infer<ReturnType<typeof createVehicleSchema>>;

export function createSavedAlertSchema(t: TFunction = defaultT) {
  return z
    .object({
      adType: z.enum(["Offer", "Need", "Any"]),
      originCity: z.string().trim().max(128).optional(),
      destinationCity: z.string().trim().max(128).optional(),
      fromDate: z.string().optional(),
      toDate: z.string().optional(),
      maxPrice: z
        .string()
        .optional()
        .refine(
          (v) => !v || (Number.isFinite(Number(v)) && Number(v) >= 0 && Number(v) <= 9999999),
          t("validation.priceNonNegative")
        ),
      minSeats: z
        .string()
        .optional()
        .refine(
          (v) => !v || (Number.isInteger(Number(v)) && Number(v) >= 1 && Number(v) <= 50),
          t("validation.availableSeatsMin")
        ),
      luggageSize: z.enum(["", "None", "Small", "Medium", "Large"]).optional(),
      petsAllowed: z.enum(["", "true", "false"]).optional(),
      smokingAllowed: z.enum(["", "true", "false"]).optional(),
      flexiblePickup: z.enum(["", "true", "false"]).optional(),
    })
    .refine((data) => Boolean(data.originCity?.trim() || data.destinationCity?.trim()), {
      message: t("validation.alertCityRequired"),
      path: ["originCity"],
    })
    .refine((data) => !data.fromDate || !data.toDate || data.fromDate <= data.toDate, {
      message: t("validation.alertDateRange"),
      path: ["toDate"],
    });
}

export type SavedAlertFormValues = z.infer<ReturnType<typeof createSavedAlertSchema>>;

export function createTransportNeedSchema(t: TFunction = defaultT) {
  return z.object({
    personCount: z
      .number({ message: t("validation.personCountRequired") })
      .int()
      .min(1, t("validation.personCountMin"))
      .max(50),
    price: z.number().min(0, t("validation.priceNonNegative")),
    startAt: z
      .date({ message: t("validation.startAtRequired") })
      .refine((d) => d > new Date(), t("validation.startAtFuture")),
    description: z.string().max(512).nullable().optional(),
    instantBookEnabled: z.boolean().optional(),
    instantBookVerifiedOnly: z.boolean().optional(),
    instantBookExcludeRecentNoShows: z.boolean().optional(),
    instantBookMinRating: z.number().min(1).max(5).nullable().optional(),
  });
}

export const transportNeedSchema = createTransportNeedSchema();

export function createTransportOfferSchema(t: TFunction = defaultT) {
  return z
    .object({
      availableSeatCount: z
        .number({ message: t("validation.seatCountRequired") })
        .int()
        .min(1, t("validation.availableSeatsMin"))
        .max(50),
      price: z.number().min(0, t("validation.priceNonNegative")),
      acceptedPaymentMethods: z
        .array(z.enum(["Cash", "BankTransfer"]))
        .optional()
        .default([]),
      paymentInstructions: z
        .string()
        .max(300, t("validation.paymentInstructionsTooLong"))
        .nullable()
        .optional(),
      startAt: z
        .date({ message: t("validation.startAtRequired") })
        .refine((d) => d > new Date(), t("validation.startAtFuture")),
      description: z.string().max(512).nullable().optional(),
      instantBookEnabled: z.boolean().optional(),
      instantBookVerifiedOnly: z.boolean().optional(),
      instantBookExcludeRecentNoShows: z.boolean().optional(),
      instantBookMinRating: z.number().min(1).max(5).nullable().optional(),
    })
    .refine((data) => data.price <= 0 || data.acceptedPaymentMethods.length > 0, {
      message: t("validation.paymentMethodRequired"),
      path: ["acceptedPaymentMethods"],
    });
}

export const transportOfferSchema = createTransportOfferSchema();

export function createStopLocationItemSchema(t: TFunction = defaultT) {
  return z.object({
    id: z.string().optional(),
    city: z.string().trim().min(1, t("validation.cityRequired")).max(128),
    address: z.string().trim().max(256),
    latitude: z.number().min(-90).max(90).nullable().optional(),
    longitude: z.number().min(-180).max(180).nullable().optional(),
    estimatedOffsetMinutes: z
      .number()
      .int()
      .min(0, t("validation.stopOffsetRange"))
      .max(10080, t("validation.stopOffsetRange"))
      .nullable()
      .optional(),
    priceFromStart: z
      .number()
      .min(0, t("validation.priceNonNegative"))
      .max(9999999.99)
      .nullable()
      .optional(),
  });
}

export function validateStopLocations(
  stops: StopLocationDraft[],
  t: TFunction = defaultT
): {
  valid: boolean;
  rowErrors: Array<{ cityError?: string; offsetError?: string; priceError?: string }>;
} {
  const itemSchema = createStopLocationItemSchema(t);
  let valid = true;
  const rowErrors = stops.map((stop) => {
    const parsed = itemSchema.safeParse({
      id: stop.id,
      city: stop.city ?? "",
      address: stop.address ?? "",
      latitude: stop.latitude ?? null,
      longitude: stop.longitude ?? null,
      estimatedOffsetMinutes: stop.estimatedOffsetMinutes ?? null,
      priceFromStart: stop.priceFromStart ?? null,
    });
    if (parsed.success) {
      return {};
    }
    valid = false;
    const fields = parsed.error.flatten().fieldErrors;
    return {
      cityError: fields.city?.[0],
      offsetError: fields.estimatedOffsetMinutes?.[0],
      priceError: fields.priceFromStart?.[0],
    };
  });
  return { valid, rowErrors };
}

export function createEditAdSchema(
  isNeed: boolean,
  t: TFunction = defaultT,
  minEditableSeats = 1,
  orderedBookedStopIds: ReadonlyArray<string> = []
) {
  const effectiveMinCount = !isNeed && minEditableSeats > 1 ? minEditableSeats : 1;
  const countMinMessage =
    !isNeed && minEditableSeats > 1
      ? t("validation.availableSeatsOccupiedMin", {
          count: minEditableSeats,
          min: minEditableSeats,
        })
      : t("validation.countMin");

  return z
    .object({
      startLocationId: z.string().optional(),
      startCountry: z.string().trim().min(1, t("validation.startCountryRequired")).max(128),
      startProvince: z.string().trim().max(128).optional(),
      startCity: z.string().trim().min(1, t("validation.startCityRequired")).max(128),
      startAddress: z.string().trim().min(1, t("validation.startAddressRequired")).max(256),
      startDescription: z.string().trim().max(512).optional(),
      startLatitude: z.number().min(-90).max(90).nullable().optional(),
      startLongitude: z.number().min(-180).max(180).nullable().optional(),
      destLocationId: z.string().optional(),
      destCountry: z.string().trim().min(1, t("validation.destCountryRequired")).max(128),
      destProvince: z.string().trim().max(128).optional(),
      destCity: z.string().trim().min(1, t("validation.destCityRequired")).max(128),
      destAddress: z.string().trim().min(1, t("validation.destAddressRequired")).max(256),
      destDescription: z.string().trim().max(512).optional(),
      destLatitude: z.number().min(-90).max(90).nullable().optional(),
      destLongitude: z.number().min(-180).max(180).nullable().optional(),
      count: z
        .number({ message: t("validation.countNumber") })
        .int()
        .min(effectiveMinCount, countMinMessage)
        .max(50),
      price: z
        .number({ message: t("validation.priceNumber") })
        .min(0, t("validation.priceNonNegative")),
      startAt: z
        .string()
        .min(1, t("validation.startAtRequired"))
        .refine((v) => {
          if (!v.trim()) return true;
          const parsed = new Date(v);
          return Number.isNaN(parsed.getTime()) || parsed.getTime() > Date.now();
        }, t("validation.startAtFuture")),
      description: z.string().trim().max(512).optional(),
      luggageSize: z.enum(["None", "Small", "Medium", "Large"]).nullable().optional(),
      petsAllowed: z.boolean().nullable().optional(),
      smokingAllowed: z.boolean().nullable().optional(),
      flexiblePickup: z.boolean().nullable().optional(),
      stopLocations: isNeed
        ? z.undefined().optional()
        : z.array(createStopLocationItemSchema(t)).max(10).optional(),
      vehicleId: z.string().optional(),
      vehicleMake: z.string().trim().max(128).optional(),
      vehicleModel: z.string().trim().max(128).optional(),
      vehicleColor: z.string().trim().max(64).optional(),
      vehicleNumber: isNeed
        ? z.string().trim().max(32).optional()
        : z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
      acceptedPaymentMethods: isNeed
        ? z.undefined().optional()
        : z.array(z.enum(["Cash", "BankTransfer"])).optional(),
      paymentInstructions: isNeed
        ? z.undefined().optional()
        : z.string().trim().max(300, t("validation.paymentInstructionsTooLong")).optional(),
      instantBookEnabled: z.boolean().optional(),
      instantBookVerifiedOnly: z.boolean().optional(),
      instantBookExcludeRecentNoShows: z.boolean().optional(),
      instantBookMinRating: z.number().min(1).max(5).nullable().optional(),
    })
    .refine(
      (data) =>
        !areWizardLocationsIdentical(
          {
            country: data.startCountry,
            province: data.startProvince,
            city: data.startCity,
            address: data.startAddress,
            description: data.startDescription,
            latitude: data.startLatitude ?? null,
            longitude: data.startLongitude ?? null,
          },
          {
            country: data.destCountry,
            province: data.destProvince,
            city: data.destCity,
            address: data.destAddress,
            description: data.destDescription,
            latitude: data.destLatitude ?? null,
            longitude: data.destLongitude ?? null,
          },
          data.startLocationId,
          data.destLocationId,
          t("common.defaultCountry")
        ),
      {
        message: t("validation.destinationMatchesStart"),
        path: ["destAddress"],
      }
    )
    .refine((data) => isNeed || data.price <= 0 || (data.acceptedPaymentMethods?.length ?? 0) > 0, {
      message: t("validation.paymentMethodRequired"),
      path: ["acceptedPaymentMethods"],
    })
    .superRefine((data, ctx) => {
      if (isNeed || orderedBookedStopIds.length === 0) {
        return;
      }
      const violation = validateBookedStopsIntegrity(
        data.stopLocations ?? [],
        orderedBookedStopIds
      );
      if (violation === "removed") {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          message: t("validation.bookedStopsRemoved"),
          path: ["stopLocations"],
        });
      } else if (violation === "reordered") {
        ctx.addIssue({
          code: z.ZodIssueCode.custom,
          message: t("validation.bookedStopsReordered"),
          path: ["stopLocations"],
        });
      }
    });
}

export type EditAdFormValues = z.infer<ReturnType<typeof createEditAdSchema>>;

export function createOfferFormSchema(
  minSeats: number,
  t: TFunction = defaultT,
  usingSavedVehicle = false,
  usingExistingOffer = false
) {
  if (usingExistingOffer) {
    return z.object({
      vehicleMake: z.custom<string | undefined>(() => true),
      vehicleModel: z.custom<string | undefined>(() => true),
      vehicleColor: z.custom<string | undefined>(() => true),
      vehicleNumber: z.custom<string | undefined>(() => true),
      saveVehicleToProfile: z.custom<boolean | undefined>(() => true),
      availableSeatCount: z.custom<number | undefined>(() => true),
      price: z.custom<number | undefined>(() => true),
      description: z.custom<string | undefined>(() => true),
      pickupStopId: z.string().optional(),
      dropoffStopId: z.string().optional(),
    });
  }
  return z.object({
    vehicleMake: z.string().trim().max(128).optional(),
    vehicleModel: z.string().trim().max(128).optional(),
    vehicleColor: z.string().trim().max(64).optional(),
    vehicleNumber: usingSavedVehicle
      ? z.string().trim().max(32).optional()
      : z.string().trim().min(1, t("validation.vehicleNumberRequired")).max(32),
    saveVehicleToProfile: z.boolean().optional(),
    availableSeatCount: z
      .number({ message: t("validation.seatCountNumber") })
      .int()
      .min(minSeats, t("validation.seatCountMin", { min: minSeats }))
      .max(50),
    price: z
      .number({ message: t("validation.priceNumber") })
      .min(0, t("validation.priceNonNegative")),
    description: z.string().trim().max(512).optional(),
    pickupStopId: z.string().optional(),
    dropoffStopId: z.string().optional(),
  });
}

export type OfferFormValues = z.infer<ReturnType<typeof createOfferFormSchema>>;

export function createRequestFormSchema(maxSeats: number, t: TFunction = defaultT) {
  const safeMax = Math.max(1, maxSeats);
  return z.object({
    personCount: z
      .number({ message: t("validation.personCountNumber") })
      .int()
      .min(1, t("validation.personCountMin"))
      .max(safeMax, t("validation.personCountMax", { max: safeMax })),
    price: z
      .number({ message: t("validation.priceNumber") })
      .min(0, t("validation.priceNonNegative")),
    description: z.string().trim().max(512).optional(),
    pickupStopId: z.string().optional(),
    dropoffStopId: z.string().optional(),
  });
}

export type RequestFormValues = z.infer<ReturnType<typeof createRequestFormSchema>>;

export function createCancelMatchSchema(t: TFunction = defaultT) {
  return z.object({
    reason: z.string().max(300, t("validation.cancelReasonTooLong")).optional(),
  });
}

export type CancelMatchFormValues = z.infer<ReturnType<typeof createCancelMatchSchema>>;

export function createReportNoShowSchema(t: TFunction = defaultT) {
  return z.object({
    reason: z.string().max(300, t("validation.noShowReasonTooLong")).optional(),
  });
}

export type ReportNoShowFormValues = z.infer<ReturnType<typeof createReportNoShowSchema>>;

export function createDisputeNoShowSchema(t: TFunction = defaultT) {
  return z.object({
    reason: z
      .string()
      .trim()
      .min(1, t("validation.disputeReasonRequired"))
      .max(500, t("validation.disputeReasonTooLong")),
  });
}

export type DisputeNoShowFormValues = z.infer<ReturnType<typeof createDisputeNoShowSchema>>;

export const REPORT_CATEGORIES: readonly ReportCategory[] = [
  "Harassment",
  "UnsafeBehavior",
  "SpamScam",
  "NoShow",
  "Other",
];

export function createReportSchema(t: TFunction = defaultT) {
  return z.object({
    category: z
      .string()
      .refine(
        (val): val is ReportCategory => (REPORT_CATEGORIES as readonly string[]).includes(val),
        {
          message: t("moderation.categoryRequired"),
        }
      ),
    reason: z
      .string()
      .trim()
      .min(1, t("moderation.reasonRequired"))
      .max(1000, t("moderation.reasonTooLong", { max: 1000 })),
  });
}

export type ReportFormValues = z.infer<ReturnType<typeof createReportSchema>>;

export const locationValidation = (location: LocationDraft): ILocationValidationProps => {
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
  transportNeed: TransportNeedDraft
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
  transportOffer: TransportOfferDraft
): ITransportOfferValidationProps => {
  const state = ValidationInitializer.initialTransportOfferValidationState();
  const result = createTransportOfferSchema().safeParse({
    availableSeatCount: transportOffer.availableSeatCount,
    price: transportOffer.price ?? 0,
    acceptedPaymentMethods: transportOffer.acceptedPaymentMethods ?? [],
    paymentInstructions: transportOffer.paymentInstructions ?? null,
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
    state.acceptedPaymentMethodsError = Boolean(fields.acceptedPaymentMethods?.length);
    if (fields.acceptedPaymentMethods?.[0]) {
      state.acceptedPaymentMethodsErrorText = fields.acceptedPaymentMethods[0];
    }
    state.paymentInstructionsError = Boolean(fields.paymentInstructions?.length);
    if (fields.paymentInstructions?.[0]) {
      state.paymentInstructionsErrorText = fields.paymentInstructions[0];
    }
    state.startAtError = Boolean(fields.startAt?.length);
    if (fields.startAt?.[0]) {
      state.startAtErrorText = fields.startAt[0];
    }
    state.anyError =
      state.availableSeatCountError ||
      state.priceError ||
      Boolean(state.acceptedPaymentMethodsError) ||
      Boolean(state.paymentInstructionsError) ||
      state.startAtError;
  }

  return state;
};

export const vehicleValidation = (vehicle: VehicleDraft): IVehicleValidationProps => {
  const state = ValidationInitializer.initialVehicleValidationState();
  const result = createVehicleSchema().safeParse({
    make: vehicle.make,
    model: vehicle.model,
    color: vehicle.color ?? null,
    defaultSeatCount: vehicle.defaultSeatCount ?? null,
    number: vehicle.number ?? "",
  });

  if (!result.success) {
    const fields = result.error.flatten().fieldErrors;
    state.numberError = Boolean(fields.number?.length);
    if (fields.number?.[0]) {
      state.numberErrorText = fields.number[0];
    }
    state.colorError = Boolean(fields.color?.length);
    if (fields.color?.[0]) {
      state.colorErrorText = fields.color[0];
    }
    state.defaultSeatCountError = Boolean(fields.defaultSeatCount?.length);
    if (fields.defaultSeatCount?.[0]) {
      state.defaultSeatCountErrorText = fields.defaultSeatCount[0];
    }
    state.anyError = state.numberError || state.colorError || state.defaultSeatCountError;
  }

  return state;
};

export const CHAT_MESSAGE_MAX_LENGTH = 1000;

export function createChatMessageSchema(t: TFunction = defaultT) {
  return z.object({
    content: z
      .string()
      .trim()
      .min(1, t("validation.chatMessageRequired"))
      .max(
        CHAT_MESSAGE_MAX_LENGTH,
        t("validation.chatMessageTooLong", { max: CHAT_MESSAGE_MAX_LENGTH })
      ),
  });
}

export type ChatMessageFormValues = z.infer<ReturnType<typeof createChatMessageSchema>>;
