import type {
  AccountDataExportModel,
  ApiPaths,
  BlockedUserModel,
  CreateSavedAlertRequest,
  CreateUserBlockRequest,
  JwtResponse,
  LoginRequest,
  LogoutRequest,
  RefreshTokenRequest,
  RegisterRequest,
  SavedAlertModel,
  SessionModel,
} from "./types";
import type { IAuth } from "../types/IAuth";

describe("OpenAPI generated contract types", () => {
  it("exposes expected v1 auth and transport routes", () => {
    const expectedRoutes: Array<keyof ApiPaths> = [
      "/api/v1/Account/Login",
      "/api/v1/Account/Register",
      "/api/v1/Account/Refresh",
      "/api/v1/Account/Logout",
      "/api/v1/Account/Sessions",
      "/api/v1/Account/Sessions/{id}",
      "/api/v1/Account/ExportData",
      "/api/v1/Account/Blocks",
      "/api/v1/Account/Blocks/{blockedUserId}",
      "/api/v1/TransportNeeds",
      "/api/v1/TransportOffers",
      "/api/v1/Transports/Latest",
      "/api/v1/Locations",
      "/api/v1/Vehicles",
      "/api/v1/Alerts",
    ];

    expect(expectedRoutes).toHaveLength(15);
  });

  it("keeps auth and alert request/response DTOs compatible with generated schema", () => {
    const alertRequest: CreateSavedAlertRequest = {
      adType: "Offer",
      originCity: "Tallinn",
      destinationCity: "Tartu",
    };
    const alertModel: SavedAlertModel = {
      id: "alert-1",
      adType: "Offer",
      originCity: "Tallinn",
      destinationCity: "Tartu",
      isActive: true,
    };
    expect(alertRequest.originCity).toBe("Tallinn");
    expect(alertModel.adType).toBe("Offer");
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
      refreshToken: "refresh-token",
      expiresAt: "2026-12-08T00:15:00Z",
      firstname: "Test",
      lastname: "User",
    };
    const refreshReq: RefreshTokenRequest = {
      refreshToken: "refresh-token",
      deviceName: "Chrome on Windows",
    };
    const logoutReq: LogoutRequest = {
      refreshToken: "refresh-token",
    };
    const sessionModel: SessionModel = {
      id: "session-1",
      deviceName: "Chrome on Windows",
      createdAt: "2026-12-08T00:00:00Z",
      expiresAt: "2027-03-08T00:00:00Z",
      isCurrent: true,
    };
    expect(refreshReq.refreshToken).toBe("refresh-token");
    expect(logoutReq.refreshToken).toBe("refresh-token");
    expect(sessionModel.isCurrent).toBe(true);
    const auth: IAuth = {
      token: jwt.token ?? "",
      firstname: jwt.firstname ?? "",
      lastname: jwt.lastname ?? "",
    };

    const blockReq: CreateUserBlockRequest = {
      blockedUserId: "user-2",
    };
    const blockedUser: BlockedUserModel = {
      id: "block-1",
      blockedUserId: "user-2",
      firstName: "Bob",
      lastName: "Kivi",
    };
    const exportModel: AccountDataExportModel = {
      exportedAt: "2026-12-08T00:00:00Z",
      profile: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
      },
      vehicles: [],
      locations: [],
      ads: { offers: [], needs: [] },
      bookings: [],
      reviews: [],
      notifications: [],
    };
    expect(exportModel.profile?.email).toBe("mari@rideshare.ee");
    expect(blockReq.blockedUserId).toBe("user-2");
    expect(blockedUser.firstName).toBe("Bob");

    expect(loginPayload.email).toBe("user@example.com");
    expect(registerPayload.firstname).toBe("Test");
    expect(auth.token).toBe("jwt-token");
  });
});
