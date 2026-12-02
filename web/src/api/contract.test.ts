import type { ApiPaths, JwtResponse, LoginRequest, RegisterRequest } from "./types";
import type { IAuth } from "../types/IAuth";

describe("OpenAPI generated contract types", () => {
  it("exposes expected v1 auth and transport routes", () => {
    const expectedRoutes: Array<keyof ApiPaths> = [
      "/api/v1/Account/Login",
      "/api/v1/Account/Register",
      "/api/v1/TransportNeeds",
      "/api/v1/TransportOffers",
      "/api/v1/Transports/Latest",
      "/api/v1/Locations",
      "/api/v1/Vehicles",
    ];

    expect(expectedRoutes).toHaveLength(7);
  });

  it("keeps auth request and response DTOs compatible with generated schema", () => {
    const loginPayload: LoginRequest = {
      email: "user@example.com",
      password: "Password1",
    };
    const registerPayload: RegisterRequest = {
      email: "user@example.com",
      password: "Password1",
      passwordConfirmation: "Password1",
      firstname: "Test",
      lastname: "User",
    };
    const jwt: JwtResponse = {
      token: "jwt-token",
      firstname: "Test",
      lastname: "User",
    };
    const auth: IAuth = {
      token: jwt.token ?? "",
      firstname: jwt.firstname ?? "",
      lastname: jwt.lastname ?? "",
    };

    expect(loginPayload.email).toBe("user@example.com");
    expect(registerPayload.firstname).toBe("Test");
    expect(auth.token).toBe("jwt-token");
  });
});
