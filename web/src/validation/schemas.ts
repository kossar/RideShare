import { z } from "zod";

const PASSWORD_REGEX = /^(?=.*\d)(?=.*[a-z])(?=.*[A-Z]).{8,}$/;

export const loginSchema = z.object({
  email: z.string().trim().min(1, "E-mail on kohustuslik").email("Vigane e-maili aadress"),
  password: z.string().min(1, "Parool on kohustuslik"),
});

export type LoginFormValues = z.infer<typeof loginSchema>;

export const registerSchema = z
  .object({
    firstname: z.string().trim().min(2, "Eesnimi peab olema vähemalt 2 tähemärki"),
    lastname: z.string().trim().min(2, "Perekonnanimi peab olema vähemalt 2 tähemärki"),
    phoneNumber: z.string().trim().min(2, "Telefoninumber on kohustuslik"),
    email: z.string().trim().email("Vigane e-maili aadress"),
    password: z
      .string()
      .regex(
        PASSWORD_REGEX,
        "Parool peab olema vähemalt 8 märki ning sisaldama suurtähte, väiketähte ja numbrit"
      ),
    passwordConfirmation: z.string().min(1, "Parooli kinnitus on kohustuslik"),
  })
  .refine((data) => data.password === data.passwordConfirmation, {
    message: "Paroolid ei ühti",
    path: ["passwordConfirmation"],
  });

export type RegisterFormValues = z.infer<typeof registerSchema>;

export const profileSchema = z.object({
  firstName: z.string().trim().min(1, "Eesnimi on kohustuslik").max(128),
  lastName: z.string().trim().min(1, "Perekonnanimi on kohustuslik").max(128),
  email: z.string().trim().email("Vigane e-maili aadress").max(128),
  phoneNumber: z.string().trim().max(64, "Telefoninumber on liiga pikk").optional(),
});

export type ProfileFormValues = z.infer<typeof profileSchema>;

export const locationSchema = z.object({
  country: z.string().trim().min(1, "Riik on kohustuslik").max(128),
  province: z.string().max(128).nullable().optional(),
  city: z.string().trim().min(1, "Linn on kohustuslik").max(128),
  address: z.string().trim().min(1, "Aadress on kohustuslik").max(256),
  description: z.string().max(512).nullable().optional(),
});

export const vehicleSchema = z.object({
  make: z.string().max(128).nullable().optional(),
  model: z.string().max(128).nullable().optional(),
  number: z.string().trim().min(1, "Registrinumber on kohustuslik").max(32),
});

export const transportNeedSchema = z.object({
  personCount: z.number().int().min(1, "Inimeste arv peab olema vähemalt 1").max(50),
  price: z.number().min(0, "Hind ei saa olla negatiivne"),
  startAt: z
    .date({ message: "Algusaeg on kohustuslik" })
    .refine((d) => d > new Date(), "Algusaeg peab olema tulevikus"),
  description: z.string().max(512).nullable().optional(),
});

export const transportOfferSchema = z.object({
  availableSeatCount: z.number().int().min(1, "Vabade kohtade arv peab olema vähemalt 1").max(50),
  price: z.number().min(0, "Hind ei saa olla negatiivne"),
  startAt: z
    .date({ message: "Algusaeg on kohustuslik" })
    .refine((d) => d > new Date(), "Algusaeg peab olema tulevikus"),
  description: z.string().max(512).nullable().optional(),
});
