import {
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
      firstname: "Ott",
      lastname: "Kossar",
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
      transportOfferSchema.safeParse({ availableSeatCount: 3, price: 15, startAt: futureDate })
        .success
    ).toBe(true);
    expect(
      transportOfferSchema.safeParse({ availableSeatCount: 0, price: 15, startAt: futureDate })
        .success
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
});
