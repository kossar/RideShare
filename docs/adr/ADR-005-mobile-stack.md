# ADR-005: Mobile Application Stack (React Native + Expo + TypeScript)

- **Status:** Accepted
- **Date:** 2026-12-15
- **Related Issues:** #415
- **Related Docs:** [ADR-001](ADR-001-monorepo-structure.md), [ADR-004](ADR-004-vite-and-contract-testing.md), [`docs/mobile-api.md`](../mobile-api.md)

## Context

Per [ADR-001](ADR-001-monorepo-structure.md), RideShare is organized as a single monorepo with `/mobile` reserved alongside `/backend`, `/web`, and `/contracts`. The backend is already mobile-ready ([`docs/mobile-api.md`](../mobile-api.md)): it exposes rotating single-use refresh tokens with family reuse detection (`/api/v1/Account/Refresh`), push device registration (`/api/v1/Devices`) with FCM HTTP v1 delivery, a JWT-authenticated SignalR hub (`/hubs/rides`), domain verification endpoints (`/.well-known/apple-app-site-association` and `/.well-known/assetlinks.json`), and a client bootstrap config endpoint (`/api/v1/App/config`).

Before scaffolding `/mobile`, we must lock in the mobile technology stack, `/mobile` directory layout, OpenAPI contract sharing, secure token storage, real-time SignalR reconnection behavior, push/deep-link integration, and testing/CI standards.

## Decision

### 1. Stack Choice: React Native (Expo + TypeScript)

Adopt **React Native with the Expo SDK (managed workflow with config plugins) and strict TypeScript** (`"strict": true`) for `/mobile`.

**Rationale:**

- **Contract & Language Alignment with `/web`:** Both `/web` and `/mobile` use TypeScript, `openapi-typescript` generated types from `contracts/openapi.json`, `zod` validation, `i18next` (`et` / `en`) localization, and `@microsoft/signalr` client semantics—allowing DTOs, validation patterns, and real-time event handling to align across web and mobile without cross-language translation.
- **EAS Build, Submit & OTA Ergonomics:** Expo Application Services (EAS Build / EAS Submit / EAS Update) eliminate manual Xcode and Gradle project maintenance for standard releases while supporting OTA JavaScript/asset bugfix updates and native config plugins when native SDKs are required.
- **Native Platform Integrations:** Expo provides first-class support for hardware-backed credential storage (`expo-secure-store`), Universal Links / Android App Links (`associatedDomains` and `intentFilters` via Expo Router), and native push notifications (FCM HTTP v1 device tokens).
- **Alternatives Rejected:**
  - *Flutter (Dart):* Requires duplicating OpenAPI codegen, `zod` schemas, SignalR client logic, and i18n tooling in a second language ecosystem.
  - *Bare React Native CLI:* Adds permanent native project upgrade overhead without EAS Build/OTA ergonomics.
  - *Separate native Swift + Kotlin apps:* Doubles UI and client-state implementation and maintenance effort.

### 2. Monorepo Layout (`/mobile`)

Matching [ADR-001](ADR-001-monorepo-structure.md), `/mobile` lives at the repository root with its own `package.json` and lockfile (mirroring `/web` so dependency trees, Metro/Expo tooling, and GitHub Actions caches stay isolated from `/web`):

```text
/mobile
  AGENTS.md                 # Mobile-scoped rules (created when /mobile is scaffolded)
  app.config.ts             # Expo config (bundleId/package, associatedDomains, intentFilters, scheme)
  package.json              # Includes "generate:api": "openapi-typescript ../contracts/openapi.json -o src/api/generated.ts"
  tsconfig.json             # Strict TypeScript ("strict": true)
  app/                      # Expo Router file-based routes matching canonical deep-link paths
  src/
    api/
      generated.ts          # Auto-generated from contracts/openapi.json (never hand-edited)
      types.ts              # Domain type aliases re-exported from ./generated
      client.ts             # HTTP client (Bearer header, single-flight 401 refresh, X-Correlation-ID, ProblemDetails)
      contract.test.ts      # Compile-time + schema compatibility tests against generated.ts
    auth/
      tokenStorage.ts       # expo-secure-store wrapper for refreshToken + in-memory accessToken
    realtime/
      RealtimeService.ts    # SignalR /hubs/rides client with reconnect, AppState, and REST backfill
    notifications/
      pushService.ts        # Native FCM/APNs token registration (/api/v1/Devices) & tap routing
    navigation/
      linking.ts            # Deep-link & Universal/App Link path resolution
    i18n/                   # Shared et / en translation namespaces
    screens/                # Feature screen components
```

### 3. OpenAPI Contract Generation & Sync Strategy

`contracts/openapi.json` remains the single contract source of truth ([ADR-004](ADR-004-vite-and-contract-testing.md)).

- **Generated Target:** `/mobile` consumes OpenAPI types generated directly into `mobile/src/api/generated.ts` via `openapi-typescript` (defined as `"generate:api": "openapi-typescript ../contracts/openapi.json -o src/api/generated.ts"` in `mobile/package.json`). `mobile/src/api/generated.ts` must **never** be hand-edited.
- **Automated Sync Scripts:** Both `scripts/generate-contracts.ps1` and `scripts/generate-contracts.sh`:
  1. Export `contracts/openapi.json` from `RideShare.API`.
  2. Regenerate `web/src/api/generated.ts`.
  3. Check whether `mobile/package.json` exists and defines a `generate:api` script; if so, run `npm run generate:api` in `/mobile` to keep `mobile/src/api/generated.ts` synchronized automatically. While `/mobile` is not yet scaffolded (or lacks `generate:api`), the scripts log a clear skip message and exit `0` so existing backend/web workflows are unaffected.
- **CI Drift Check:** Once `/mobile` is scaffolded, `.github/workflows/contracts-ci.yml` will install `/mobile` dependencies (`npm ci` in `mobile`) and include `mobile/src/api/generated.ts` in the `git diff --exit-code` drift check.

### 4. Authentication, Bootstrap Config & Secure Token Storage

Mobile auth must strictly follow [`docs/mobile-api.md`](../mobile-api.md) Sections 2 and 7 and `.agents/rules/security.md`:

- **Secure Storage (`expo-secure-store`):**
  - Store `refreshToken` (opaque 90-day rotating secret) **exclusively** in OS hardware-backed storage via `expo-secure-store` (iOS Keychain with `AFTER_FIRST_UNLOCK` / Android Keystore EncryptedSharedPreferences).
  - **Never** store `refreshToken` or access tokens in `AsyncStorage`, unencrypted MMKV, persisted Redux/Zustand stores, or logs.
  - Keep the short-lived `token` (15-minute JWT) in memory (with proactive refresh before `expiresAt`) so unencrypted disk persistence is minimized.
- **Single-Flight Refresh & Reuse Detection:**
  - `src/api/client.ts` must coordinate concurrent `401 Unauthorized` responses through a single in-flight `POST /api/v1/Account/Refresh` promise (passing `deviceName`), queueing parallel callers and replaying them once the new `JwtResponse` arrives.
  - On `200 OK`, replace **both** `token` and `refreshToken` immediately (refresh tokens are single-use).
  - On `401` from `/Account/Refresh` (expired, revoked, or server-side family reuse detected), clear `expo-secure-store`, disconnect SignalR, and reset navigation to the sign-in screen. Transient network/`5xx` errors must preserve stored credentials so offline transitions do not log users out.
- **Sign-Out:** Unregister the push token via `DELETE /api/v1/Devices?pushToken=...`, call `POST /api/v1/Account/Logout` with `{ refreshToken }`, and wipe `expo-secure-store` plus in-memory state.
- **Cold-Start Bootstrap (`GET /api/v1/App/config`):** Respect `Cache-Control: public, max-age=300`, fail open on transient network errors, show a blocking notice when `maintenanceMode` is `true`, enforce a non-dismissible upgrade gate when installed version `< iosMinVersion` / `androidMinVersion`, and offer a dismissible prompt below `latestVersion`.

### 5. Real-Time SignalR Reconnection Strategy (`/hubs/rides`)

Mobile uses `@microsoft/signalr` against `/hubs/rides` with parity to `web/src/services/RealtimeService.ts` and mobile lifecycle awareness:

- **Fresh Token Factory:** Configure `accessTokenFactory` to return a valid in-memory JWT, invoking the single-flight refresh flow proactively if the token is expired or near expiry before connecting or reconnecting.
- **Backoff & Lifecycle Handling:**
  - Use `withAutomaticReconnect([0, 2000, 5000, 10000, 30000])` plus a fallback retry timer if `onclose` fires.
  - Subscribe to React Native `AppState` (`active` vs `background`/`inactive`) and `@react-native-community/netinfo`: pause or cleanly close idle socket connections when backgrounded to preserve battery, and reconnect immediately when returning to `active` or regaining connectivity.
- **Group Re-Join & REST Backfill:**
  - On `onreconnected` and foreground resume, re-invoke `JoinRide(transportId)` for all active ride chat screens and backfill missed state via REST (`GET /api/v1/Transports/{id}/messages`, `GET /api/v1/Notifications`).
  - Handle `ChatMessageReceived`, `NotificationCreated`, `MatchStatusChanged`, and `RideCheckInUpdated` events.

### 6. Push Notifications & Deep-Link Integration

- **Push Notifications (`/api/v1/Devices`):**
  - Because `RideShare.API` dispatches directly via **FCM HTTP v1** (`docs/mobile-api.md` Section 4), `/mobile` must obtain native **FCM/APNs device push tokens** (e.g., via `@react-native-firebase/messaging` or `expo-notifications` `getDevicePushTokenAsync()` configured with Firebase/FCM, **not** `ExponentPushToken[...]`).
  - Register and upsert the token via `POST /api/v1/Devices` (`platform: "iOS" | "Android"`, `pushToken`, `deviceName`) on sign-in, token rotation, and authenticated startup; unregister on sign-out.
  - Create the Android notification channel `rideshare_notifications` to match the backend FCM `android.notification.channel_id` payload.
- **Deep Links & Universal/App Links:**
  - Configure Expo `ios.associatedDomains` (`applinks:<host>`) and `android.intentFilters` (`autoVerify: true`) matching the backend `/.well-known/apple-app-site-association` and `/.well-known/assetlinks.json` endpoints, plus custom scheme fallback (`rideshare://`).
  - Map both incoming Universal/App Links and FCM `data.linkUrl` / `data.relatedTransportId` notification taps to canonical app routes defined in `docs/mobile-api.md` Section 6 (`/transportoffers/{offerId}`, `/transportneeds/{needId}`, `/my-schedule?reviewTransportId={transportId}`, `/identity/confirm-email`, `/identity/reset-password`, `/trip/{token}`).

### 7. Testing, Verification & CI Expectations

- **Unit & Component Tests:** Jest (`jest-expo`) + `@testing-library/react-native` covering `tokenStorage` (`expo-secure-store` mocks), single-flight 401 refresh/reuse handling, SignalR reconnect + `JoinRide` recovery, deep-link route parsing, form validation (`zod`), and `src/api/contract.test.ts`.
- **Static Checks:** `tsc --noEmit`, ESLint (`no-console: error`, strict TypeScript), Prettier, and `npm audit --audit-level=high`.
- **E2E Verification:** Maestro (or Detox) smoke flows for critical user journeys (auth, browse/match, ride chat) against a test API or mock server, plus EAS Preview simulator/emulator builds.
- **CI/CD & Local Verification:** Per [ADR-001](ADR-001-monorepo-structure.md), add a path-filtered `.github/workflows/mobile-ci.yml` (`paths: ['mobile/**', 'contracts/**']`), extend `scripts/verify.ps1` / `scripts/verify.sh` with `-Scope mobile` once `/mobile` is scaffolded, and trigger store builds on `mobile-v*` tags via EAS with isolated GitHub Environments for App Store Connect and Google Play credentials.

## Consequences

- **Positive:** Maximum type and contract reuse between `/web` and `/mobile` via `contracts/openapi.json`; hardware-backed token security by design; deterministic SignalR/push/deep-link architecture aligned with existing backend endpoints; non-breaking contract script integration prior to `/mobile` scaffolding.
- **Negative / Mitigations:** Native modules (`expo-secure-store`, Firebase Messaging, Universal/App Links) require an Expo Development Build (custom dev client via EAS or local prebuild) rather than Expo Go for full push/deep-link testing; CI workflows must maintain isolated caches and `paths:` filters for `/mobile` once scaffolded.
