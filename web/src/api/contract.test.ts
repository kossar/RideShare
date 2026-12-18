import type {
  AccountDataExportModel,
  ApiPaths,
  BlockedUserModel,
  CheckInTransportRequest,
  CloneTransportAdRequest,
  CreateSavedAlertRequest,
  CreateReportRequest,
  CreateUserBlockRequest,
  FrequentRouteModel,
  JwtResponse,
  LoginRequest,
  LogoutRequest,
  MatchStatusChangedEvent,
  NotificationPreferencesResponse,
  RefreshTokenRequest,
  RegisterDeviceRequest,
  RegisterRequest,
  ReportModel,
  ReportNoShowRequest,
  RideCheckInUpdatedEvent,
  SavedAlertModel,
  ScheduleItemModel,
  SessionModel,
  SetSavedAlertActiveRequest,
  TransportMatchModel,
  TransportOfferModel,
  TransportOfferQueryParams,
  UpdateNotificationPreferencesRequest,
  UpdateSavedAlertRequest,
  UpdateTransportNeedRequest,
  UpdateTransportOfferRequest,
  UpdateTransportRequest,
  UpdateVehicleRequest,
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
      "/api/v1/TransportNeeds/{id}/clone",
      "/api/v1/TransportOffers",
      "/api/v1/TransportOffers/{id}/clone",
      "/api/v1/Transports/Latest",
      "/api/v1/Transports/frequent-routes",
      "/api/v1/Transports/suggestions",
      "/api/v1/Transports/{id}",
      "/api/v1/Transports/{id}/complete",
      "/api/v1/Transports/{id}/no-show",
      "/api/v1/Transports/{id}/check-in",
      "/api/v1/Locations",
      "/api/v1/Vehicles",
      "/api/v1/Alerts",
      "/api/v1/Alerts/{id}",
      "/api/v1/Alerts/{id}/active",
      "/api/v1/Alerts/{id}/matches",
      "/api/v1/Notifications/preferences",
      "/api/v1/Devices",
      "/api/v1/Devices/{id}",
    ];

    expect(expectedRoutes).toHaveLength(29);
  });

  it("keeps auth and alert request/response DTOs compatible with generated schema", () => {
    const alertRequest: CreateSavedAlertRequest = {
      adType: "Offer",
      originCity: "Tallinn",
      destinationCity: "Tartu",
      luggageSize: "Medium",
      petsAllowed: true,
      smokingAllowed: false,
      flexiblePickup: true,
    };
    const updateAlertRequest: UpdateSavedAlertRequest = {
      adType: "Any",
      originCity: "Tallinn",
      luggageSize: "Large",
    };
    const setAlertActiveRequest: SetSavedAlertActiveRequest = {
      isActive: false,
    };
    const alertModel: SavedAlertModel = {
      id: "alert-1",
      adType: "Offer",
      originCity: "Tallinn",
      destinationCity: "Tartu",
      matchingActiveCount: 2,
      isActive: true,
      createdAt: "2026-12-08T00:00:00Z",
    };
    expect(alertRequest.originCity).toBe("Tallinn");
    expect(updateAlertRequest.adType).toBe("Any");
    expect(setAlertActiveRequest.isActive).toBe(false);
    expect(alertModel.adType).toBe("Offer");
    const loginPayload: LoginRequest = {
      email: "user@example.com",
      password: "Password1",
    };
    const registerPayload: RegisterRequest = {
      email: "user@example.com",
      password: "Password1",
      passwordConfirmation: "Password1",
      firstName: "Test",
      lastName: "User",
    };
    const jwt: JwtResponse = {
      token: "jwt-token",
      refreshToken: "refresh-token",
      expiresAt: "2026-12-08T00:15:00Z",
      userId: "user-1",
      firstName: "Test",
      lastName: "User",
      roles: [],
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
      firstname: jwt.firstName ?? "",
      lastname: jwt.lastName ?? "",
    };

    const blockReq: CreateUserBlockRequest = {
      blockedUserId: "user-2",
    };
    const blockedUser: BlockedUserModel = {
      id: "block-1",
      blockedUserId: "user-2",
      firstName: "Bob",
      lastName: "Kivi",
      createdAt: "2026-12-08T00:00:00Z",
      hasUpcomingAcceptedRide: false,
    };
    const reportReq: CreateReportRequest = {
      targetUserId: "user-2",
      category: "Harassment",
      reason: "Abusive chat",
    };
    const reportModel: ReportModel = {
      id: "rep-1",
      reporterId: "user-1",
      reporterName: "Alice",
      targetUserId: "user-2",
      targetReviewIsDeleted: false,
      category: "Harassment",
      reason: "Abusive chat",
      isDisputed: false,
      status: "Open",
      createdAt: "2026-12-08T00:00:00Z",
    };
    expect(reportReq.category).toBe("Harassment");
    expect(reportModel.category).toBe("Harassment");
    const exportModel: AccountDataExportModel = {
      exportedAt: "2026-12-08T00:00:00Z",
      profile: {
        id: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        emailConfirmed: true,
        createdAt: "2026-12-08T00:00:00Z",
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
    expect(registerPayload.firstName).toBe("Test");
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
      departureReminderMinutes: [1440, 60],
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
      acceptedPaymentMethods: ["Cash"],
      id: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-1",
      submitterUserId: "user-1",
      status: "NoShow",
      createdAt: "2026-12-08T00:00:00Z",
      decisionCutoffAtUtc: null,
      personCount: 1,
      availableSeatCount: 3,
      price: 10,
      priorCompletedRidesWithViewer: 2,
      contactUnlocked: false,
      canDecide: false,
      canCancel: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canReview: false,
      hasReviewed: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      unreadMessageCount: 0,
      instantBookFallback: false,
      noShowReason: "Counterpart did not arrive",
    };
    const expiredScheduleItem: ScheduleItemModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "sched-1",
      targetAdId: "offer-1",
      targetAdType: "Offer",
      role: "Passenger",
      status: "Expired",
      originCity: "Tallinn",
      originAddress: "Viru 1",
      destinationCity: "Tartu",
      destinationAddress: "",
      startAt: "2026-12-09T09:00:00Z",
      price: 10,
      seatCount: 1,
      cancellationReason: "Plaanid muutusid",
      unreadMessageCount: 0,
      canDecide: false,
      canReview: false,
      hasReviewed: false,
      canComplete: false,
      canReportNoShow: false,
      canDisputeNoShow: false,
      hasDisputedNoShow: false,
      canConfirmAttendance: false,
      canCheckIn: false,
      canShareLiveLocation: false,
    };
    const matchEvent: MatchStatusChangedEvent = {
      transportId: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-1",
      status: "Accepted",
      occurredAtUtc: "2026-12-09T09:16:00Z",
    };
    const checkInReq: CheckInTransportRequest = {
      status: "RunningLate",
      delayMinutes: 15,
    };
    const checkInEvent: RideCheckInUpdatedEvent = {
      transportId: "match-1",
      transportNeedId: "need-1",
      transportOfferId: "offer-1",
      participantRole: "Driver",
      actorUserId: "user-1",
      status: "RunningLate",
      delayMinutes: 15,
      updatedAtUtc: "2026-12-09T08:45:00Z",
    };
    const updateNeedReq: UpdateTransportNeedRequest = {
      personCount: 2,
      price: 15,
      startAt: "2026-12-10T10:00:00Z",
    };
    const offerModel: TransportOfferModel = {
      acceptedPaymentMethods: ["Cash"],
      id: "offer-1",
      userId: "user-1",
      availableSeatCount: 3,
      remainingSeatCount: 2,
      price: 15,
      isAd: true,
      startAt: "2026-12-10T10:00:00Z",
      createdAt: "2026-12-08T10:00:00Z",
      isOwner: false,
      priorCompletedRidesWithViewer: 1,
      contactUnlocked: false,
      activeMatchCount: 0,
      isOnWaitlist: false,
      waitlistCount: 0,
      confirmedPassengers: [
        {
          userId: "user-2",
          firstName: "Kati",
          emailConfirmed: true,
          averageRating: 4.8,
          reviewCount: 4,
          personCount: 1,
          pickupCity: "Tallinn",
          dropoffCity: "Tartu",
        },
      ],
      hasBlockedCoPassenger: false,
      instantBookEnabled: true,
      instantBookVerifiedOnly: true,
      instantBookExcludeRecentNoShows: true,
      instantBookMinRating: 4.5,
      instantBookEligible: false,
      instantBookIneligibleReason: "MinRatingNotMet",
    };
    const updateOfferReq: UpdateTransportOfferRequest = {
      availableSeatCount: 3,
      price: 15,
      startAt: "2026-12-10T10:00:00Z",
      instantBookEnabled: true,
      instantBookVerifiedOnly: true,
      instantBookExcludeRecentNoShows: true,
      instantBookMinRating: 4.5,
    };
    const updateVehicleReq: UpdateVehicleRequest = {
      number: "123ABC",
    };
    const updateTransportReq: UpdateTransportRequest = {
      personCount: 2,
      price: 25,
      description: "Updated pickup note",
    };
    expect(noShowRequest.reason).toBe("Counterpart did not arrive");
    expect(noShowMatch.status).toBe("NoShow");
    expect(expiredScheduleItem.status).toBe("Expired");
    expect(matchEvent.status).toBe("Accepted");
    expect(checkInReq.status).toBe("RunningLate");
    expect(checkInEvent.participantRole).toBe("Driver");
    expect(updateNeedReq.personCount).toBe(2);
    expect(offerModel.instantBookEligible).toBe(false);
    expect(offerModel.instantBookExcludeRecentNoShows).toBe(true);
    expect(offerModel.instantBookIneligibleReason).toBe("MinRatingNotMet");
    expect(updateOfferReq.availableSeatCount).toBe(3);
    expect(updateOfferReq.instantBookExcludeRecentNoShows).toBe(true);
    expect(updateVehicleReq.number).toBe("123ABC");
    const cloneReq: CloneTransportAdRequest = {
      startAt: "2026-12-11T10:00:00Z",
      reverseRoute: true,
      copyStopLocations: true,
    };
    const frequentRoute: FrequentRouteModel = {
      originCity: "Tallinn",
      destinationCity: "Tartu",
      role: "Driver",
      sourceAdType: "Offer",
      sourceAdId: "offer-1",
      typicalPrice: 12,
      typicalSeats: 3,
      tripCount: 4,
      lastTraveledAt: "2026-12-01T10:00:00Z",
    };
    expect(cloneReq.reverseRoute).toBe(true);
    expect(frequentRoute.tripCount).toBe(4);
    expect(updateTransportReq.personCount).toBe(2);
  });

  it("exposes camelCase AdFilterParams query keys on TransportOffers and TransportNeeds", () => {
    const offerQuery: TransportOfferQueryParams = {
      page: 1,
      pageSize: 20,
      originCity: "Tallinn",
      destinationCity: "Tartu",
      fromDate: "2026-12-16",
      toDate: "2026-12-17",
      maxPrice: 15,
      minSeats: 2,
      sortBy: "priceAsc",
      originLat: 59.437,
      originLng: 24.7536,
      destLat: 58.378,
      destLng: 26.729,
      maxDetourKm: 25,
      luggageSize: "Medium",
      paymentMethod: "Cash",
      petsAllowed: true,
      smokingAllowed: false,
      flexiblePickup: true,
      instantBookOnly: false,
      includeFull: false,
      minRating: 4.5,
      verifiedEmailOnly: true,
      verifiedOnly: false,
      departureWindows: ["Morning", "Evening"],
      utcOffsetMinutes: 120,
    };
    const needQuery: NonNullable<ApiPaths["/api/v1/TransportNeeds"]["get"]["parameters"]["query"]> =
      offerQuery;

    expect(needQuery.originCity).toBe("Tallinn");
    expect(needQuery.departureWindows).toEqual(["Morning", "Evening"]);
    expect(needQuery.utcOffsetMinutes).toBe(120);
  });

  it("types mandatory query parameters as required on suggestions and device unregister endpoints", () => {
    type RequiredKeys<T> = {
      [K in keyof T]-?: Record<string, never> extends Pick<T, K> ? never : K;
    }[keyof T];
    type AssertExact<Actual, Expected> = [Actual] extends [Expected]
      ? [Expected] extends [Actual]
        ? true
        : never
      : never;

    type SuggestionsQuery =
      ApiPaths["/api/v1/Transports/suggestions"]["get"]["parameters"]["query"];
    type UnregisterDeviceQuery = ApiPaths["/api/v1/Devices"]["delete"]["parameters"]["query"];

    const suggestionsRequiredCheck: AssertExact<
      RequiredKeys<SuggestionsQuery>,
      "adType" | "adId"
    > = true;
    const unregisterRequiredCheck: AssertExact<
      RequiredKeys<UnregisterDeviceQuery>,
      "pushToken"
    > = true;

    const suggestionsQuery: SuggestionsQuery = {
      adType: "Need",
      adId: "00000000-0000-0000-0000-000000000001",
    };
    const unregisterQuery: UnregisterDeviceQuery = {
      pushToken: "fcm-token-123",
    };

    expect(suggestionsRequiredCheck).toBe(true);
    expect(unregisterRequiredCheck).toBe(true);
    expect(suggestionsQuery.adType).toBe("Need");
    expect(unregisterQuery.pushToken).toBe("fcm-token-123");
  });
});
