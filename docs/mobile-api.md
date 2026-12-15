# RideShare Mobile API Integration Guide

This document is the integration reference for mobile clients (iOS, Android, Flutter, React Native) consuming the **RideShare v1 API** and real-time **SignalR** hub.

The machine-readable OpenAPI contract lives at [`contracts/openapi.json`](../contracts/openapi.json) and is the single source of truth for REST endpoints, DTO schemas, nullable fields, string enums, and RFC 7807 error payloads.

---

## 1. Base Conventions & Codegen Ergonomics

- **API Base Path:** `/api/v1` (e.g. `https://<host>/api/v1/...`)
- **SignalR Hub Path:** `/hubs/rides`
- **Timestamps:** All `date-time` fields are serialized as ISO-8601 UTC strings (`Z`). Send UTC timestamps in requests.
- **UUIDs:** All entity IDs are GUID/UUID strings (`format: uuid`).
- **Operation IDs:** Every OpenAPI operation defines a unique `operationId` formatted as `<Controller>_<Action>` (for example, `Account_Login`, `Devices_RegisterDevice`, `Transports_Accept`).
- **Nullability & Required Properties:** Non-nullable C# reference and value types omit `nullable: true` and are listed in OpenAPI `required` arrays; genuinely optional properties are annotated with `nullable: true`.
- **Enum Serialization:** All enum values serialize and deserialize as strings (case-insensitive on input where parsed by backend validators; canonical PascalCase/camelCase strings in OpenAPI `enum` lists), never integers. Invalid enum query values (such as `sortBy` on public listings or `status` on `/mine` endpoints) return `400 ValidationProblemDetails`.
- **Name Field Casing:** All DTOs (`Register`, `JwtResponse`, `UserProfile`, `PosterContactModel`, `PublicUserProfileModel`, `BlockedUserModel`) use camelCase `firstName` and `lastName`. For backwards compatibility, `POST /api/v1/Account/Register` accepts `firstname`/`lastname` case-insensitively on input.
- **PUT Update Payloads:** `PUT /api/v1/TransportNeeds/{id}`, `PUT /api/v1/TransportOffers/{id}`, and `PUT /api/v1/Vehicles/{id}` accept dedicated request schemas (`UpdateTransportNeedRequest`, `UpdateTransportOfferRequest`, `UpdateVehicleRequest`) that exclude server-owned read-only fields (`userId`, `scheduleId`, `createdAt`, `isOwner`, `remainingSeatCount`, `poster`). Omitting `id` in the JSON body is allowed; if supplied, it must match the route `id`.
- **Correlation IDs:** Clients may send `X-Correlation-ID` (max 64 characters matching `[A-Za-z0-9._-]`). The server echoes `X-Correlation-ID` on every HTTP response.

### Error Responses (RFC 7807 `ProblemDetails`)

All `4xx` and `5xx` error responses use `Content-Type: application/problem+json` and conform to RFC 7807:

- **Validation errors (`400 Bad Request`):** `ValidationProblemDetails`
  ```json
  {
    "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
    "title": "One or more validation errors occurred.",
    "status": 400,
    "instance": "/api/v1/Devices",
    "errors": {
      "Platform": ["Platform must be 'iOS', 'Android', or 'Web'."]
    }
  }
  ```
- **Domain, auth, conflict, rate-limit, and server errors (`400`, `401`, `403`, `404`, `409`, `423`, `429`, `500`):** `ProblemDetails`
  ```json
  {
    "title": "Invalid email or password.",
    "status": 401,
    "instance": "/api/v1/Account/Login"
  }
  ```
- **Rate Limiting (`429 Too Many Requests`):** Auth endpoints (`Login`, `Register`, `Refresh`, `ChangePassword`, `ForgotPassword`, `ResetPassword`, `ConfirmEmail`, `ResendConfirmationEmail`, `ExportData`) are rate-limited (`10` requests per `60` seconds per client IP + endpoint by default). When rejected, HTTP `429` includes a `Retry-After` header (in seconds) and a `ProblemDetails` body.

---

## 2. Authentication & Refresh Token Lifecycle

### Endpoints

| Operation | Method & Path | Auth | Notes |
| --- | --- | --- | --- |
| `Account_Register` | `POST /api/v1/Account/Register` | Anonymous | Creates user, sends email verification link, opens a session family, returns `JwtResponse`. |
| `Account_Login` | `POST /api/v1/Account/Login` | Anonymous | Authenticates credentials (lockout after 5 failed attempts for 15 min -> `423 Locked`), opens a session family, returns `JwtResponse`. |
| `Account_Refresh` | `POST /api/v1/Account/Refresh` | Anonymous | Rotates a refresh token and returns a new `JwtResponse`. |
| `Account_Logout` | `POST /api/v1/Account/Logout` | Optional Bearer | Revokes the supplied `refreshToken` family, or the caller's current `session_id` if no token is provided. Returns `204 No Content`. |
| `Account_GetSessions` | `GET /api/v1/Account/Sessions` | Bearer JWT | Returns paginated active login sessions (`PagedResult<SessionModel>`). |
| `Account_RevokeSession` | `DELETE /api/v1/Account/Sessions/{id}` | Bearer JWT | Revokes a single session family (`204 No Content`). |
| `Account_RevokeOtherSessions` | `DELETE /api/v1/Account/Sessions` | Bearer JWT | Revokes all active sessions except the current `session_id` (`204 No Content`). |
| `Account_ChangePassword` | `POST /api/v1/Account/ChangePassword` | Bearer JWT | Updates password, rotates security stamp, revokes old sessions, and issues a fresh `JwtResponse`. |

### Token Shapes & Lifetimes

- **Access Token (`token`):** Short-lived HMAC-SHA256 JWT (default **15 minutes**, exact UTC expiration returned in `expiresAt`).
  - Include in HTTP requests via `Authorization: Bearer <token>`.
  - Claims include user ID (`NameIdentifier`), `session_id` (the token family GUID), and `AspNet.Identity.SecurityStamp`.
  - Validated with `ClockSkew = 0` and checked against user deletion, lockout, and current `SecurityStamp` on every request.
- **Refresh Token (`refreshToken`):** Opaque 64-byte Base64Url secret (default **90 days** TTL). Stored server-side as a lowercase hex SHA-256 hash only.
- **Device Identification (`deviceName`):** `Login`, `Register`, and `Refresh` accept an optional `deviceName` string (max 256 chars, e.g. `"iPhone 15 Pro (iOS 18)"`). If omitted, the server derives a label from the `User-Agent` header.

### Rotation & Reuse Detection Flow

1. Store `refreshToken` in secure OS storage (iOS Keychain / Android Keystore EncryptedSharedPreferences) and `token` in memory or secure storage.
2. When an API call fails with `401 Unauthorized` (or proactively shortly before `expiresAt`), invoke **single-flight** refresh:
   - Ensure only **one** `POST /api/v1/Account/Refresh` request is in flight at a time across concurrent requests; queue parallel callers behind the same promise/future.
3. On `200 OK`:
   - **Replace both** `token` and `refreshToken` immediately — refresh tokens are **single-use**.
   - Replay queued API requests with the new `Authorization: Bearer <token>`.
4. **Reuse Detection:**
   - Presenting an already-rotated or revoked `refreshToken` triggers server-side reuse detection, which **revokes the entire token family** (`FamilyId`) and returns `401 Unauthorized`.
   - On `401` from `/Account/Refresh`, clear local credentials, disconnect SignalR, and route the user to the sign-in screen.
5. **Logout:**
   - Call `POST /api/v1/Account/Logout` with `{ "refreshToken": "<current>" }` (and optionally `Authorization: Bearer <token>`), then delete local tokens and unregister the push device token (see Section 4).

---

## 3. Real-Time SignalR Integration (`/hubs/rides`)

RideShare exposes a single SignalR hub at `/hubs/rides` protected by `[Authorize]` (JWT Bearer).

### Connection & Authentication

- **Transport & Auth:**
  - Standard SignalR clients send the JWT via `Authorization: Bearer <token>` during `/hubs/rides/negotiate` and via `?access_token=<token>` on WebSocket upgrades (`OnMessageReceived` extracts `access_token` for paths starting with `/hubs`).
  - When skipping negotiation (WebSockets-only), pass `?access_token=<url-encoded-jwt>` directly on the WebSocket URL.
- **Automatic User Group:**
  - On `OnConnectedAsync`, the server automatically subscribes the connection to its private user group (`user:<userId>`).
  - If the JWT is missing, invalid, expired, or belongs to a deleted/locked user, the handshake/upgrade fails with `401 Unauthorized`.
- **Reconnection & Token Refresh:**
  - Because access tokens expire every 15 minutes, always supply an `accessTokenFactory` / `AccessTokenProvider` that returns the **latest** valid JWT (refreshing via `/api/v1/Account/Refresh` if expired before reconnecting).
  - After a reconnect, **re-invoke `JoinRide(transportId)`** for every active ride chat view, and fetch missed messages/notifications via REST (`GET /api/v1/Transports/{id}/messages`, `GET /api/v1/Notifications`).

### Hub Methods (Client -> Server)

| Method | Signature | Behavior |
| --- | --- | --- |
| `JoinRide` | `JoinRide(transportId: string /* uuid */)` | Verifies the caller is either the passenger (`NeedUserId`) or driver (`OfferUserId`) of the match; otherwise throws `HubException`. Adds connection to `ride:<transportId>`. |
| `LeaveRide` | `LeaveRide(transportId: string /* uuid */)` | Unsubscribes the connection from `ride:<transportId>`. |

### Hub Events (Server -> Client)

All JSON payloads use camelCase property names.

#### 1. `ChatMessageReceived`
Broadcast to `ride:<transportId>` when `POST /api/v1/Transports/{id}/messages` succeeds.

Payload (`ChatMessageModel`):
```json
{
  "id": "8e1c2b9a-4f3b-4c6e-9a1d-2b3c4d5e6f70",
  "transportId": "3f9a1b2c-1111-2222-3333-444455556666",
  "senderId": "a1b2c3d4-0000-1111-2222-333344445555",
  "senderName": "Mari Tamm",
  "content": "Olen 5 minuti pärast kohal.",
  "createdAt": "2026-12-09T09:15:00Z",
  "readAt": null,
  "isOwnMessage": false
}
```
> **Note:** `isOwnMessage` is set from the REST caller's perspective when broadcast (`false` for the receiver or check `senderId === currentUserId` on the client to determine bubble alignment reliably).

#### 2. `NotificationCreated`
Broadcast to `user:<recipientUserId>` when an in-app notification is created for that user.

Payload (`NotificationModel`):
```json
{
  "id": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
  "type": "MatchAccepted",
  "title": "Ride request accepted",
  "body": "Driver accepted your seat request.",
  "linkUrl": "/transportoffers/22222222-2222-2222-2222-222222222222",
  "relatedTransportId": "3f9a1b2c-1111-2222-3333-444455556666",
  "isRead": false,
  "readAt": null,
  "createdAt": "2026-12-09T09:16:00Z"
}
```
Allowed `type` values (`ENotificationType`):
`OfferReceived`, `RequestReceived`, `MatchAccepted`, `MatchDeclined`, `MatchCancelled`, `ChatMessageReceived`, `AlertMatched`, `ReviewReminder`, `RideUpdated`, `DepartureReminder`.

#### 3. `MatchStatusChanged`
Broadcast to `user:<passengerUserId>` and `user:<driverUserId>` whenever a match is created, accepted, declined, cancelled, or completed.

Payload (`MatchStatusChangedEvent`, exposed in OpenAPI `components/schemas/RideShare.Application.DTOs.Transport.MatchStatusChangedEvent`):
```json
{
  "transportId": "3f9a1b2c-1111-2222-3333-444455556666",
  "transportNeedId": "11111111-1111-1111-1111-111111111111",
  "transportOfferId": "22222222-2222-2222-2222-222222222222",
  "status": "Accepted",
  "occurredAtUtc": "2026-12-09T09:16:00Z"
}
```
Allowed `status` values (`ETransportStatus`):
`Submitted`, `Accepted`, `Denied`, `Completed`, `Cancelled`, `NoShow`, `Expired`.

#### 4. `RideCheckInUpdated`
Broadcast to `user:<passengerUserId>` and `user:<driverUserId>` when either participant updates their ride-day check-in status via `POST /api/v1/Transports/{id}/check-in` (accepted matches within `[StartAt - 2h, StartAt + 6h]`; supports `Idempotency-Key`).

Payload (`RideCheckInUpdatedEvent`, exposed in OpenAPI `components/schemas/RideShare.Application.DTOs.Transport.RideCheckInUpdatedEvent`):
```json
{
  "transportId": "3f9a1b2c-1111-2222-3333-444455556666",
  "transportNeedId": "11111111-1111-1111-1111-111111111111",
  "transportOfferId": "22222222-2222-2222-2222-222222222222",
  "participantRole": "Driver",
  "actorUserId": "a1b2c3d4-0000-1111-2222-333344445555",
  "status": "RunningLate",
  "delayMinutes": 15,
  "updatedAtUtc": "2026-12-09T08:45:00Z"
}
```
- `participantRole`: `"Driver"` or `"Passenger"`.
- `status` (`ECheckInStatus`): `"None"`, `"OnTheWay"`, `"ArrivedAtPickup"`, `"RunningLate"` (requests to `POST /api/v1/Transports/{id}/check-in` accept `"OnTheWay"`, `"ArrivedAtPickup"`, or `"RunningLate"`).
- `delayMinutes`: Optional integer (`5`..`60`), only valid when `status` is `"RunningLate"`.
- Also dispatches a localized `RideUpdated` notification (`templateKey: "notification.rideCheckInUpdated"`) and push notification to the counterpart's registered `UserDevice`s when the status or delay changes.

#### 5. `RideLocationUpdated`
Broadcast to `user:<passengerUserId>` for each **accepted** passenger on the `TransportOffer` whenever the driver updates or stops live location sharing via `POST /api/v1/TransportOffers/{id}/live-location` or `DELETE /api/v1/TransportOffers/{id}/live-location` (available within `[StartAt - 1h, StartAt + 6h]` when at least one `Accepted` match exists; rate-limited to `30` requests per `60` seconds per user + endpoint by default).

Payload (`RideLocationUpdatedEvent`, exposed in OpenAPI `components/schemas/RideShare.Application.DTOs.Transport.RideLocationUpdatedEvent`):
```json
{
  "transportOfferId": "22222222-2222-2222-2222-222222222222",
  "isActive": true,
  "latitude": 59.43696,
  "longitude": 24.75353,
  "heading": 142.5,
  "updatedAtUtc": "2026-12-09T09:10:00Z",
  "expiresAtUtc": "2026-12-09T09:25:00Z"
}
```
When the driver stops sharing (`DELETE /api/v1/TransportOffers/{id}/live-location`), `isActive` is `false`, `latitude`/`longitude`/`heading`/`expiresAtUtc` are `null`, and `updatedAtUtc` reflects the stop timestamp:
```json
{
  "transportOfferId": "22222222-2222-2222-2222-222222222222",
  "isActive": false,
  "latitude": null,
  "longitude": null,
  "heading": null,
  "updatedAtUtc": "2026-12-09T09:18:00Z",
  "expiresAtUtc": null
}
```
- `transportOfferId`: UUID of the `TransportOffer` (also exposed as `ScheduleItemModel.transportOfferId` on matched schedule items, including driver offers on ride requests).
- `isActive`: `true` while live sharing is active; `false` when the driver explicitly stops sharing.
- `latitude`, `longitude`: Latest-only WGS84 coordinates (`-90..90`, `-180..180`); no historical GPS breadcrumbs are stored.
- `heading`: Optional compass bearing in degrees (`0..360`).
- `updatedAtUtc`, `expiresAtUtc`: Server UTC timestamps. Each `POST` refreshes a 15-minute ephemeral TTL capped at `StartAt + 6h`. Live coordinates are automatically cleared when all accepted matches complete/cancel/no-show or when `expiresAtUtc` passes, and are exposed on `ScheduleItemModel.liveLocation` (active `Accepted` matches) and `PublicTripShareModel.liveLocation` (active non-revoked/non-expired `/trip/{token}` links).

---

## 4. Push Device Registration (`/api/v1/Devices`) & Notification Preferences

### Device Endpoints

All `/api/v1/Devices` endpoints require `Authorization: Bearer <token>`.

| Operation | Method & Path | Request / Query | Response |
| --- | --- | --- | --- |
| `Devices_GetDevices` | `GET /api/v1/Devices` | `page` (default `1`), `pageSize` (default `20`, max `100`) | `200 OK` -> `PagedResult<UserDeviceModel>` |
| `Devices_RegisterDevice` | `POST /api/v1/Devices` | `RegisterDeviceRequest` | `200 OK` -> `UserDeviceModel` |
| `Devices_UnregisterDeviceByToken` | `DELETE /api/v1/Devices?pushToken=...` | Query `pushToken` (required) | `204 No Content` / `400` / `404` |
| `Devices_UnregisterDeviceById` | `DELETE /api/v1/Devices/{id}` | Route `id` (UUID) | `204 No Content` / `403` / `404` |

### `RegisterDeviceRequest` Validation & Upsert Semantics

```json
{
  "platform": "iOS",
  "pushToken": "fcm-or-apns-device-token",
  "deviceName": "iPhone 15 Pro"
}
```

- `platform`: Required string matching `EDevicePlatform`: `"iOS"`, `"Android"`, or `"Web"` (case-insensitive on input; canonical enum string returned in `UserDeviceModel.platform`).
- `pushToken`: Required non-whitespace string, max **512** characters.
- `deviceName`: Optional string, max **256** characters.
- **Upsert & Reassignment:** `POST /api/v1/Devices` is idempotent by `pushToken`. If the same token already exists for the current user, `lastSeenAt` and `platform`/`deviceName` are updated. If a different user signs in on the same device and registers the same `pushToken`, ownership transfers cleanly to the new authenticated user.
- **On Logout / Token Rotation:**
  - Call `POST /api/v1/Devices` whenever APNs/FCM issues a new token or on app startup while authenticated.
  - Call `DELETE /api/v1/Devices?pushToken=<token>` (or `DELETE /api/v1/Devices/{id}`) before clearing auth tokens on sign-out so the previous user stops receiving push notifications on that device.

### Notification Preferences (`/api/v1/Notifications/preferences`)

- `GET /api/v1/Notifications/preferences` returns `NotificationPreferencesResponse` with one item per `ENotificationType` (`emailEnabled`, `pushEnabled`, `inAppEnabled`).
- `PUT /api/v1/Notifications/preferences` accepts `UpdateNotificationPreferencesRequest` to update per-type channel toggles (including `pushEnabled`).

### Push Delivery & FCM HTTP v1 Payload Shape

When `pushEnabled` is `true` for the notification type, the backend dispatches a push message to every active `UserDevice` registered for the recipient:

- **FCM HTTP v1 Payload (`Provider: Fcm`):**
  ```json
  {
    "message": {
      "token": "<registered-fcm-token>",
      "notification": {
        "title": "Ride request accepted",
        "body": "Driver accepted your seat request."
      },
      "data": {
        "type": "MatchAccepted",
        "linkUrl": "/transportoffers/22222222-2222-2222-2222-222222222222",
        "relatedTransportId": "3f9a1b2c-1111-2222-3333-444455556666"
      },
      "android": {
        "priority": "HIGH",
        "notification": {
          "channel_id": "rideshare_notifications"
        }
      },
      "apns": {
        "headers": {
          "apns-priority": "10"
        },
        "payload": {
          "aps": {
            "sound": "default"
          }
        }
      }
    }
  }
  ```
  - `data.type` contains the `ENotificationType` string; `data.linkUrl` and `data.relatedTransportId` (UUID string) are included when non-null.
  - `android` (channel ID `rideshare_notifications`) is included for `"Android"` devices; `apns` (`apns-priority: 10`, default sound) is included for `"iOS"` devices (via FCM APNs bridge).
  - **Stale-Token Pruning & Resilience:** Permanent FCM errors (`UNREGISTERED` / `INVALID_ARGUMENT`) automatically deactivate the stale `UserDevice` record on the server. Transient FCM/network errors are logged and never fail the calling API request.

- **Server Configuration (`PushNotifications` section):**
  - `PushNotifications:Provider` (`PUSH_NOTIFICATIONS_PROVIDER`): `"Logging"` (safe default for local dev/test; logs without external delivery) or `"Fcm"` (production FCM HTTP v1 delivery).
  - `PushNotifications:Fcm:ProjectId` (`PUSH_NOTIFICATIONS_FCM_PROJECT_ID`): Firebase project ID (required when `Provider=Fcm`).
  - `PushNotifications:Fcm:ServiceAccountJson` (`PUSH_NOTIFICATIONS_FCM_SERVICE_ACCOUNT_JSON`) or `PushNotifications:Fcm:CredentialsPath` (`PUSH_NOTIFICATIONS_FCM_CREDENTIALS_PATH`): Google service account JSON credentials (`client_email`, `private_key`) for OAuth 2.0 `firebase.messaging` access tokens (one is required when `Provider=Fcm`).

---

## 5. Pagination Conventions

All paginated list endpoints accept `page` and `pageSize` query parameters and return `PagedResult<T>`:

- **Query Parameters:**
  - `page`: `int32`, default `1` (values `< 1` normalize to `1`).
  - `pageSize`: `int32`, default `20`, clamped to `1..100` (`PaginationParams.MaxPageSize = 100`; values `<= 0` normalize to `20`).
- **Response Envelope (`PagedResult<T>`):**
  ```json
  {
    "items": [],
    "page": 1,
    "pageSize": 20,
    "totalCount": 42,
    "totalPages": 3
  }
  ```
- **Paginated Endpoints:**
  - `GET /api/v1/TransportNeeds` & `GET /api/v1/TransportNeeds/mine`
  - `GET /api/v1/TransportOffers` & `GET /api/v1/TransportOffers/mine`
  - `GET /api/v1/Locations`
  - `GET /api/v1/Vehicles`
  - `GET /api/v1/Alerts`
  - `GET /api/v1/Devices`
  - `GET /api/v1/Account/Sessions`
  - `GET /api/v1/Account/Blocks`
- **Bounded Non-Paged Endpoints (`limit` / `count`):**
  - `GET /api/v1/Transports/Latest?count=10` (`count` clamped to `1..50`)
  - `GET /api/v1/Transports/schedule?limit=50&includePast=false` (`limit` clamped to `1..100`)
  - `GET /api/v1/Transports/{id}/messages?limit=100` (`limit` clamped to `1..100`)
  - `GET /api/v1/Notifications?limit=30` (`limit` clamped to `1..100`)
  - `GET /api/v1/Reviews/user/{userId}?limit=20` (`limit` clamped to `1..50`)
  - `GET /api/v1/Locations/geocode?q=...&limit=5` (`limit` clamped to `1..10`)

---

## 6. Deep-Link Routes & Notification Navigation

Notifications (both `NotificationModel.linkUrl` over REST/SignalR and `data.linkUrl` / `data.type` / `data.relatedTransportId` in FCM push payloads) emit relative app routes matching the web router in `web/src/App.tsx`. Mobile clients should map these paths (and Universal Links / App Links pointing to the same paths) to native screens:

| Route Pattern | Source / Trigger | Mobile Destination |
| --- | --- | --- |
| `/transportoffers/{offerId}` | `RequestReceived`, `MatchAccepted`, `MatchDeclined`, `MatchCancelled`, `ChatMessageReceived` (offer ad), `AlertMatched` (offer alert) | Ride Offer Detail screen for `offerId` (UUID); optionally open match/chat panel using `relatedTransportId`. |
| `/transportneeds/{needId}` | `OfferReceived`, `MatchAccepted`, `MatchDeclined`, `MatchCancelled`, `ChatMessageReceived` (need ad), `AlertMatched` (need alert) | Ride Request (Need) Detail screen for `needId` (UUID); optionally open match/chat panel using `relatedTransportId`. |
| `/my-schedule?reviewTransportId={transportId}` | `ReviewReminder` (emitted after ride completion grace period) | My Schedule screen, opening the review modal/sheet for `transportId`. |
| `/identity/confirm-email?email={email}&token={token}` | Verification email link | Email confirmation handler calling `POST /api/v1/Account/ConfirmEmail`. |
| `/identity/reset-password?email={email}&token={token}` | Password reset email link | Reset Password screen calling `POST /api/v1/Account/ResetPassword`. |
| `/trip/{token}` (and `/trips/*`) | Revocable trip safety share link | Public Trip Safety Summary screen calling `GET /api/v1/TripShares/{token}`. |

### Additional Deep-Linkable App Routes

- `/transportoffers` — Browse Ride Offers (supports filter query params: `originCity`, `destinationCity`, `fromDate`, `toDate`, `maxPrice`, `minSeats`, `sortBy`, `luggageSize`, `petsAllowed`, `smokingAllowed`, `flexiblePickup`, `originLat`, `originLng`, `destLat`, `destLng`, `maxDetourKm`)
- `/transportneeds` — Browse Ride Requests
- `/my-schedule` — Upcoming & past rides / bookings
- `/my-ads` — User's own active & past listings (`?status=active` | `past`)
- `/account/profile` — Profile, active sessions, blocked users, notification preferences, GDPR data export
- `/faq` — Frequently Asked Questions

### Universal Links (iOS) & Android App Links (`.well-known`)

RideShare.API exposes anonymous, non-redirecting domain verification endpoints outside the `/api/v1` OpenAPI contract (proxied at `/.well-known/` by `web/nginx.conf`):

| Endpoint | Auth | Response when Configured | Response when Unconfigured |
| --- | --- | --- | --- |
| `GET /.well-known/apple-app-site-association` | Anonymous | `200 OK`, `Content-Type: application/json`, `Cache-Control: public, max-age=3600`, AASA JSON (`applinks.details` covering `/transportoffers/*`, `/transportneeds/*`, `/my-schedule*`, `/identity/confirm-email*`, `/identity/reset-password*`, `/trip/*`, `/trips/*`) | `404 Not Found` (`Cache-Control: no-store`) |
| `GET /.well-known/assetlinks.json` | Anonymous | `200 OK`, `Content-Type: application/json`, `Cache-Control: public, max-age=3600`, Digital Asset Links JSON array (`delegate_permission/common.handle_all_urls`, `namespace: "android_app"`) | `404 Not Found` (`Cache-Control: no-store`) |

#### Server Configuration (`DeepLinks` section)

- `DeepLinks:AppleAppId` (`DEEP_LINKS_APPLE_APP_ID`): Full `<TeamId>.<BundleId>` (e.g. `ABCDE12345.ee.rideshare.app`). Takes precedence over `AppleTeamId` + `IosBundleId` when set.
- `DeepLinks:AppleTeamId` (`DEEP_LINKS_APPLE_TEAM_ID`) + `DeepLinks:IosBundleId` (`DEEP_LINKS_IOS_BUNDLE_ID`): Alternative to `AppleAppId` (both must be non-empty when `AppleAppId` is unset).
- `DeepLinks:AndroidPackageName` (`DEEP_LINKS_ANDROID_PACKAGE_NAME`): Android application package name (e.g. `ee.rideshare.app`).
- `DeepLinks:AndroidSha256CertFingerprints` (`DEEP_LINKS_ANDROID_SHA256_CERT_FINGERPRINTS`): One or more colon-separated SHA-256 signing certificate fingerprints (JSON array in `appsettings` or comma/semicolon-separated string in `.env`).
- `DeepLinks:Paths`: Optional override list of AASA path patterns (defaults to `/transportoffers/*`, `/transportneeds/*`, `/my-schedule*`, `/identity/confirm-email*`, `/identity/reset-password*`, `/trip/*`, `/trips/*`).
- `DeepLinks:CacheMaxAgeSeconds`: Optional `Cache-Control` `max-age` in seconds (default `3600`).

---

## 7. Client Bootstrap Config, Version Gating & Maintenance Status

Mobile clients should fetch the anonymous bootstrap config endpoint on cold start (and optionally when returning to the foreground) to enforce minimum supported app versions, surface optional update prompts, display maintenance notices, and resolve support/legal links.

### Endpoint

- **Method & Path:** `GET /api/v1/App/config`
- **Operation ID:** `App_GetConfig`
- **Auth:** Anonymous (no Bearer token required)
- **Caching:** `Cache-Control: public, max-age=300` (5 minutes)
- **Response (`200 OK` -> `AppClientConfigModel`):**
  ```json
  {
    "iosMinVersion": "1.0.0",
    "iosLatestVersion": "1.2.0",
    "iosStoreUrl": "https://apps.apple.com/app/id000000000",
    "androidMinVersion": "1.0.0",
    "androidLatestVersion": "1.2.0",
    "androidStoreUrl": "https://play.google.com/store/apps/details?id=ee.rideshare.app",
    "maintenanceMode": false,
    "maintenanceMessage": "",
    "supportEmail": "rideshare@info.ee",
    "privacyPolicyUrl": "https://rideshare.ee/privacy",
    "termsOfServiceUrl": "https://rideshare.ee/terms"
  }
  ```

All fields are non-null. When optional settings are omitted in server configuration, `iosMinVersion`/`androidMinVersion` default to `"1.0.0"`, `iosLatestVersion`/`androidLatestVersion` default to the corresponding resolved min version, `iosStoreUrl`/`androidStoreUrl`/`maintenanceMessage` default to `""`, `maintenanceMode` defaults to `false`, `supportEmail` defaults to `"rideshare@info.ee"`, and `privacyPolicyUrl`/`termsOfServiceUrl` default to `{Frontend:BaseUrl}/privacy` and `{Frontend:BaseUrl}/terms` (`https://rideshare.ee/privacy` and `https://rideshare.ee/terms` by default).

### Recommended Client Upgrade-Check & Maintenance Behavior

1. **Maintenance Check (`maintenanceMode`):**
   - If `maintenanceMode` is `true`, pause normal navigation and display a blocking maintenance notice screen.
   - Show `maintenanceMessage` when non-empty, or a localized fallback message when `maintenanceMessage` is `""`, along with a **Retry** button that re-fetches `/api/v1/App/config`.
2. **Force-Upgrade Gate (`iosMinVersion` / `androidMinVersion`):**
   - Compare the installed semantic app version (`MAJOR.MINOR.PATCH`, ignoring build metadata) against the platform's `minVersion`.
   - If `installedVersion < minVersion`, show a **non-dismissible** force-update screen that directs the user to `iosStoreUrl` / `androidStoreUrl` (when non-empty).
3. **Soft-Update Prompt (`iosLatestVersion` / `androidLatestVersion`):**
   - If `installedVersion >= minVersion` and `installedVersion < latestVersion`, show a **dismissible** update banner or prompt (remember dismissed version locally so the user is not nagged on every launch) linking to the platform store URL.
4. **Resilience:**
   - Respect `Cache-Control: public, max-age=300` (avoid hammering the endpoint on every screen transition) and **fail open** on transient offline/network errors so existing users can still open the app when offline or behind flaky connectivity.

### Server Configuration (`AppConfig` section)

- `AppConfig:IosMinVersion` (`APP_CONFIG_IOS_MIN_VERSION`)
- `AppConfig:IosLatestVersion` (`APP_CONFIG_IOS_LATEST_VERSION`)
- `AppConfig:IosStoreUrl` (`APP_CONFIG_IOS_STORE_URL`)
- `AppConfig:AndroidMinVersion` (`APP_CONFIG_ANDROID_MIN_VERSION`)
- `AppConfig:AndroidLatestVersion` (`APP_CONFIG_ANDROID_LATEST_VERSION`)
- `AppConfig:AndroidStoreUrl` (`APP_CONFIG_ANDROID_STORE_URL`)
- `AppConfig:MaintenanceMode` (`APP_CONFIG_MAINTENANCE_MODE`)
- `AppConfig:MaintenanceMessage` (`APP_CONFIG_MAINTENANCE_MESSAGE`)
- `AppConfig:SupportEmail` (`APP_CONFIG_SUPPORT_EMAIL`)
- `AppConfig:PrivacyPolicyUrl` (`APP_CONFIG_PRIVACY_POLICY_URL`)
- `AppConfig:TermsOfServiceUrl` (`APP_CONFIG_TERMS_OF_SERVICE_URL`)

---

## 8. Ephemeral Live Ride-Day Location Sharing

| Operation | Method & Path | Auth & Gating | Request / Response |
| --- | --- | --- | --- |
| `TransportOffers_UpdateLiveLocation` | `POST /api/v1/TransportOffers/{id}/live-location` | Bearer JWT; offer owner (driver) only; `>= 1` `Accepted` match within `[StartAt - 1h, StartAt + 6h]`; rate-limited (`live-location`: `30` / `60s`) | Body: `UpdateLiveLocationRequest` (`latitude`, `longitude`, optional `heading`) -> `200 OK` (`LiveLocationModel`) |
| `TransportOffers_StopLiveLocation` | `DELETE /api/v1/TransportOffers/{id}/live-location` | Bearer JWT; offer owner (driver) only; `>= 1` `Accepted` match within `[StartAt - 1h, StartAt + 6h]`; rate-limited (`live-location`: `30` / `60s`) | `204 No Content` |

- **Latest-Only Storage:** Only the latest coordinates, optional heading, `updatedAtUtc`, and `expiresAtUtc` are stored on the `TransportOffer`. Zero location history is retained.
- **Read Surfaces:** Active coordinates (`expiresAtUtc > utcNow` within the active window for `Accepted` matches) are included on `ScheduleItemModel.liveLocation` and `PublicTripShareModel.liveLocation`, and pushed in real time to accepted passengers over SignalR via `RideLocationUpdated`. Public `/trip/{token}` viewers poll `GET /api/v1/TripShares/{token}` when a link is active.


