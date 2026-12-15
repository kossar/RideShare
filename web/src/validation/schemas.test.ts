import {
  createEditAdSchema,
  createOfferFormSchema,
  createRequestFormSchema,
  locationSchema,
  loginSchema,
  profileSchema,
  registerSchema,
  transportNeedSchema,
  transportOfferSchema,
  vehicleSchema,
} from "./schemas";

describe("Zod validation schemas", () => {
  it("validates login credentials", () => {
    expect(loginSchema.safeParse({ email: "ott@rideshare.ee", password: "secret" }).success).toBe(
      true
    );
    expect(loginSchema.safeParse({ email: "invalid", password: "" }).success).toBe(false);
  });

  it("validates registration password policy and confirmation", () => {
    const valid = {
      firstName: "Ott",
      lastName: "Kossar",
      phoneNumber: "5551234",
      email: "ott@rideshare.ee",
      password: "Password1",
      passwordConfirmation: "Password1",
    };
    expect(registerSchema.safeParse(valid).success).toBe(true);
    expect(registerSchema.safeParse({ ...valid, password: "weak" }).success).toBe(false);
    expect(registerSchema.safeParse({ ...valid, passwordConfirmation: "Other123" }).success).toBe(
      false
    );
  });

  it("validates location and vehicle schemas", () => {
    expect(
      locationSchema.safeParse({ country: "Estonia", city: "Tallinn", address: "Viru 1" }).success
    ).toBe(true);
    expect(locationSchema.safeParse({ country: "Estonia", city: "", address: "" }).success).toBe(
      false
    );

    expect(vehicleSchema.safeParse({ number: "123ABC" }).success).toBe(true);
    expect(vehicleSchema.safeParse({ number: "" }).success).toBe(false);
  });

  it("validates transport need and offer schemas", () => {
    const futureDate = new Date(Date.now() + 86_400_000);
    const pastDate = new Date(Date.now() - 86_400_000);

    expect(
      transportNeedSchema.safeParse({ personCount: 2, price: 10, startAt: futureDate }).success
    ).toBe(true);
    expect(
      transportNeedSchema.safeParse({ personCount: 0, price: -1, startAt: pastDate }).success
    ).toBe(false);

    expect(
      transportOfferSchema.safeParse({
        availableSeatCount: 3,
        price: 15,
        acceptedPaymentMethods: ["Cash"],
        startAt: futureDate,
      }).success
    ).toBe(true);
    expect(
      transportOfferSchema.safeParse({
        availableSeatCount: 3,
        price: 0,
        acceptedPaymentMethods: [],
        startAt: futureDate,
      }).success
    ).toBe(true);
    expect(
      transportOfferSchema.safeParse({
        availableSeatCount: 3,
        price: 15,
        acceptedPaymentMethods: [],
        startAt: futureDate,
      }).success
    ).toBe(false);
    expect(
      transportOfferSchema.safeParse({
        availableSeatCount: 3,
        price: 15,
        acceptedPaymentMethods: ["BankTransfer"],
        paymentInstructions: "x".repeat(301),
        startAt: futureDate,
      }).success
    ).toBe(false);
    expect(
      transportOfferSchema.safeParse({
        availableSeatCount: 0,
        price: 15,
        acceptedPaymentMethods: ["Cash"],
        startAt: futureDate,
      }).success
    ).toBe(false);
  });

  it("validates user profile schema", () => {
    expect(
      profileSchema.safeParse({
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      }).success
    ).toBe(true);

    expect(
      profileSchema.safeParse({
        firstName: "",
        lastName: "Tamm",
        email: "invalid-email",
        phoneNumber: "1".repeat(65),
      }).success
    ).toBe(false);
  });

  it("validates edit ad schema for needs and offers", () => {
    const basePayload = {
      startCountry: "Estonia",
      startCity: "Tallinn",
      startAddress: "Viru 1",
      destCountry: "Estonia",
      destCity: "Tartu",
      destAddress: "Raekoja 1",
      count: 2,
      price: 15,
      startAt: "2099-12-20T12:00",
    };

    expect(createEditAdSchema(true).safeParse(basePayload).success).toBe(true);
    expect(createEditAdSchema(false).safeParse(basePayload).success).toBe(false);
    expect(
      createEditAdSchema(false).safeParse({
        ...basePayload,
        vehicleNumber: "123ABC",
        acceptedPaymentMethods: ["Cash"],
      }).success
    ).toBe(true);
    expect(
      createEditAdSchema(false).safeParse({
        ...basePayload,
        vehicleNumber: "123ABC",
        acceptedPaymentMethods: [],
      }).success
    ).toBe(false);
    expect(
      createEditAdSchema(false).safeParse({
        ...basePayload,
        price: 0,
        vehicleNumber: "123ABC",
        acceptedPaymentMethods: [],
      }).success
    ).toBe(true);

    expect(
      createEditAdSchema(true).safeParse({
        ...basePayload,
        destCountry: " estonia ",
        destCity: " TALLINN ",
        destAddress: " viru 1 ",
      }).success
    ).toBe(false);

    const pastResult = createEditAdSchema(true).safeParse({
      ...basePayload,
      startAt: "2020-01-01T10:00",
    });
    expect(pastResult.success).toBe(false);
    if (!pastResult.success) {
      expect(pastResult.error.flatten().fieldErrors.startAt).toEqual([
        "Algusaeg peab olema tulevikus",
      ]);
    }

    const emptyStartAtResult = createEditAdSchema(true).safeParse({
      ...basePayload,
      startAt: "",
    });
    expect(emptyStartAtResult.success).toBe(false);
    if (!emptyStartAtResult.success) {
      expect(emptyStartAtResult.error.flatten().fieldErrors.startAt).toEqual([
        "Algusaeg on kohustuslik",
      ]);
    }
  });

  it("validates offer and request matching form schemas", () => {
    const manualOfferSchema = createOfferFormSchema(2, undefined, false);
    expect(
      manualOfferSchema.safeParse({
        vehicleNumber: "123ABC",
        availableSeatCount: 2,
        price: 12,
      }).success
    ).toBe(true);
    expect(
      manualOfferSchema.safeParse({
        vehicleNumber: "",
        availableSeatCount: 1,
        price: 12,
      }).success
    ).toBe(false);

    const savedVehicleOfferSchema = createOfferFormSchema(2, undefined, true);
    expect(
      savedVehicleOfferSchema.safeParse({
        availableSeatCount: 3,
        price: 10,
      }).success
    ).toBe(true);

    const requestSchema = createRequestFormSchema(3);
    expect(requestSchema.safeParse({ personCount: 2, price: 10 }).success).toBe(true);
    expect(requestSchema.safeParse({ personCount: 4, price: 10 }).success).toBe(false);
  });
});
