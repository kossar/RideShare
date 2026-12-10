import type {
  AccountDataExportModel,
  ApiPaths,
  BlockedUserModel,
  CreateSavedAlertRequest,
  CreateUserBlockRequest,
  JwtResponse,
  LoginRequest,
  LogoutRequest,
  NotificationPreferencesResponse,
  RefreshTokenRequest,
  RegisterDeviceRequest,
  RegisterRequest,
  ReportNoShowRequest,
  SavedAlertModel,
  ScheduleItemModel,
  SessionModel,
  TransportMatchModel,
  UpdateNotificationPreferencesRequest,
  UserDeviceModel,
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
      "/api/v1/Transports/{id}/complete",
      "/api/v1/Transports/{id}/no-show",
      "/api/v1/Locations",
      "/api/v1/Vehicles",
      "/api/v1/Alerts",
      "/api/v1/Notifications/preferences",
      "/api/v1/Devices",
      "/api/v1/Devices/{id}",
    ];

    expect(expectedRoutes).toHaveLength(20);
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

    const prefsResponse: NotificationPreferencesResponse = {
      preferences: [
        {
          type: "OfferReceived",
          emailEnabled: true,
          pushEnabled: false,
          inAppEnabled: true,
        },
      ],
    };
    const updatePrefsRequest: UpdateNotificationPreferencesRequest = {
      preferences: [
        {
          type: "OfferReceived",
          emailEnabled: true,
          pushEnabled: false,
          inAppEnabled: true,
        },
      ],
    };
    const registerDeviceRequest: RegisterDeviceRequest = {
      platform: "iOS",
      pushToken: "apns-token-123",
      deviceName: "iPhone 15",
    };
    const userDeviceModel: UserDeviceModel = {
      id: "device-1",
      platform: "iOS",
      deviceName: "iPhone 15",
      lastSeenAt: "2026-12-08T23:00:00Z",
      createdAt: "2026-12-08T23:00:00Z",
    };
    expect(prefsResponse.preferences?.[0]?.type).toBe("OfferReceived");
    expect(updatePrefsRequest.preferences?.[0]?.pushEnabled).toBe(false);
    expect(registerDeviceRequest.platform).toBe("iOS");
    expect(userDeviceModel.platform).toBe("iOS");

    const noShowRequest: ReportNoShowRequest = { reason: "Counterpart did not arrive" };
    const noShowMatch: TransportMatchModel = {
      id: "match-1",
      status: "NoShow",
      canComplete: false,
      canReportNoShow: false,
      noShowReason: "Counterpart did not arrive",
    };
    const expiredScheduleItem: ScheduleItemModel = {
      id: "sched-1",
      status: "Expired",
      canComplete: false,
      canReportNoShow: false,
    };
    expect(noShowRequest.reason).toBe("Counterpart did not arrive");
    expect(noShowMatch.status).toBe("NoShow");
    expect(expiredScheduleItem.status).toBe("Expired");
  });
});
