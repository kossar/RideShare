import { AccountService } from "./AccountService";

describe("AccountService.validatePassword", () => {
  it("flags undefined, empty, or too-short passwords as errors", () => {
    expect(AccountService.validatePassword(undefined)).toBe(true);
    expect(AccountService.validatePassword("")).toBe(true);
    expect(AccountService.validatePassword("Test123")).toBe(true); // 7 chars
  });

  it("flags passwords missing uppercase, lowercase, or digit as errors", () => {
    expect(AccountService.validatePassword("test1234")).toBe(true); // no upper
    expect(AccountService.validatePassword("TEST1234")).toBe(true); // no lower
    expect(AccountService.validatePassword("TestTest")).toBe(true); // no digit
  });

  it("accepts valid 8+ char passwords with upper, lower, and digit", () => {
    expect(AccountService.validatePassword("Test1234")).toBe(false);
    expect(AccountService.validatePassword("Str0ng!Pass")).toBe(false);
  });
});

describe("AccountService.validateRegister", () => {
  const validPayload = {
    email: "user@rideshare.ee",
    firstname: "Mari",
    lastname: "Tamm",
    phoneNumber: "55512345",
    password: "Password1",
    passwordConfirmation: "Password1",
  };

  it("passes for a valid registration payload", () => {
    const result = AccountService.validateRegister(validPayload);
    expect(result.anyError).toBe(false);
  });

  it("flags invalid email and mismatched password confirmation", () => {
    const result = AccountService.validateRegister({
      ...validPayload,
      email: "not-an-email",
      passwordConfirmation: "Different1",
    });
    expect(result.emailError).toBe(true);
    expect(result.passwordConfirmationError).toBe(true);
    expect(result.anyError).toBe(true);
  });
});
