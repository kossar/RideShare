# ADR-006: Estonian eID Verification (Smart-ID & Mobile-ID)

- **Status:** Proposed (awaiting human approval before unblocking `#599` and `#600`)
- **Date:** 2026-12-19
- **Related Issues:** #598 (ADR), #599 (M13.2 backend implementation), #600 (M13.3 UI & trust guardrails), #596 (M12.4 Women-Only ride preference)
- **Related Docs:** [ADR-003](ADR-003-backend-clean-architecture.md), [ADR-004](ADR-004-vite-and-contract-testing.md), [`.agents/rules/security.md`](../../.agents/rules/security.md)

## Context

RideShare serves Estonian intercity and commuter carpooling, where passenger and driver trust is the primary adoption barrier. Currently, account verification is limited to email confirmation (`User.EmailConfirmed`), which is weak against throwaway accounts and does not establish real-world identity.

Estonia has near-universal adoption of government-backed electronic identity (**Smart-ID** and **Mobile-ID**, issued by SK ID Solutions AS under eIDAS). Integrating Smart-ID and Mobile-ID enables:

1. **Verified Identity Badge** on public profiles and ride listings (`PublicUserProfileModel`).
2. **Sybil / Duplicate-Account Prevention** so a banned or abusive user cannot create multiple verified accounts.
3. **Stronger `InstantBookVerifiedOnly` Guardrails** in `InstantBookEligibilityHelper`.
4. **Verified Eligibility for Women-Only Rides** (#596, #600) without relying solely on self-attestation.

Before implementing backend endpoints (#599) and UI/guardrail wiring (#600), we must decide the integration provider path, GDPR/data-minimization storage model, gender-claim derivation policy, API & security design, and sandbox/CI testing strategy.

## Decision

### 1. Integration Path: Direct SK ID Solutions Relying Party APIs (Behind `IEidVerificationProvider`)

Adopt **direct integration with SK ID Solutions Relying Party REST APIs** (Smart-ID RP API and Mobile-ID REST API) encapsulated behind a Clean Architecture interface `IEidVerificationProvider` in `RideShare.Application`.

#### Options Evaluated

| Criterion | Direct SK ID Solutions (Chosen) | Dokobit API | eID Easy |
| --- | --- | --- | --- |
| **Scope** | Smart-ID & Mobile-ID (EE, LV, LT) | Baltic eIDs + select EU methods | Global eID/QES broker (80+ methods) |
| **Use-Case Fit** | Authentication-only JSON REST API; no document signing container overhead | Built primarily around e-signing & portal workflows; authentication bundled | Multi-country broker optimized for cross-border platforms |
| **Pricing Model** | Monthly minimum (~€60/mo entry tier) + tiered per-transaction (~€0.05–€0.10/auth at low-mid volume, lower at scale) | Monthly subscription + ~€0.33–€0.44 per Estonian eID transaction | Custom quote / geographic package + broker margin |
| **GDPR Sub-Processors** | Minimal (SK ID Solutions only — the authoritative Estonian QTSP) | Additional sub-processor (Dokobit + SK) | Additional sub-processor (eID Easy + SK) |
| **Onboarding** | Commercial RP agreement with SK (Estonian/EU legal entity); free contract-less demo sandbox | Self-service / SME contract | Sales-assisted digital onboarding |
| **Maintenance Overhead** | Low-medium: 2 small REST clients + X.509 certificate chain validation against pinned SK trust anchors | Low: single REST API | Low: single OAuth2/REST API |

#### Cost Analysis (One-Time Verification per User Account)

Unlike banking logins, RideShare only invokes eID **once per user account** (with rare re-verification if a user deletes and recreates their account):

| Monthly New Verified Users | Direct SK ID Solutions (est.) | Dokobit API (est. @ €0.35/tx) | Notes |
| --- | --- | --- | --- |
| **100 / month** | ~€60/mo (tier minimum) | ~€35/mo + base plan fee | Comparable at tiny scale; direct avoids extra DPA |
| **500 / month** | ~€60–€75/mo | ~€175/mo + base plan fee | Direct saves ~€100+/mo |
| **2,000 / month** | ~€120–€200/mo | ~€700/mo + base plan fee | Direct saves ~€500+/mo |
| **10,000 / month** | ~€300–€600/mo | ~€3,500/mo + base plan fee | Direct saves ~€3,000+/mo |

*Note: Exact commercial rates must be confirmed with SK ID Solutions prior to production go-live; figures above reflect published Baltic tier ranges.*

#### Rationale & Migration Escape Hatch

- **Authentication-Only Simplicity:** RideShare does not create legally binding signed PDF/ASiC/BDoc containers. Performing authentication-only flows via `HttpClient` and validating the returned X.509 certificate + signature in .NET (`System.Security.Cryptography.X509Certificates`) avoids heavy signing SDKs and middleman fees.
- **GDPR Minimization:** Going direct removes unnecessary data intermediaries from the processing chain.
- **Provider Abstraction:** Isolating SK-specific HTTP/crypto code inside `RideShare.Infrastructure/Eid/` behind `IEidVerificationProvider` allows adding an aggregator (e.g., eID Easy or Signicat) in the future if RideShare expands beyond Estonia/Baltics without altering `RideShare.Domain`, `RideShare.Application` services, or API contracts.
- **Smart-ID API Version:** Target the current SK Smart-ID RP API (v2/v3 with phishing-resistant verification code / device-link support per SK's active lifecycle schedule) and Mobile-ID REST API v1.

---

### 2. Data Minimization, Cryptographic Hashing & GDPR Model

RideShare **MUST NEVER** persist, log, or return raw Estonian personal identification codes (`isikukood`), phone numbers submitted for Mobile-ID lookup, or raw X.509 certificates.

#### Keyed HMAC-SHA256 Duplicate-Prevention Hash

An Estonian `isikukood` has a small, structured keyspace (~1.5M living residents, `GYYMMDDSSSC` with birth date and mod-11 checksum). An unsalted SHA-256 hash would be trivially reversible by offline dictionary attack if the database were compromised, while a random per-row salt would prevent database-level uniqueness checks.

Therefore, RideShare uses a **server-side secret-keyed HMAC-SHA256**:

```text
canonicalInput = "EE:" + personalCode   // 11-digit Estonian isikukood, country-prefixed for Baltic extensibility
EidPersonalCodeHash = HexLower(HMACSHA256(key: EidVerification:IdentityHashPepper, data: UTF8(canonicalInput)))
```

- `EidVerification:IdentityHashPepper` is a 256-bit cryptographically random secret stored exclusively in `dotnet user-secrets` (local dev) and environment variables / secret manager (production) — **never** in the database or repository.
- Raw `isikukood` exists **only in transient request/handler memory** during verification completion, is immediately transformed into `EidPersonalCodeHash` and `EidVerifiedGender`, and is discarded.

#### Domain Model (`RideShare.Domain`)

Following [ADR-003](ADR-003-backend-clean-architecture.md) and `backend/AGENTS.md` rich-domain rules, couple eID fields via private setters and explicit domain methods on `User`:

- New enums in `RideShare.Domain/Enums/`:
  - `EEidProvider`: `SmartId`, `MobileId`
  - `EVerifiedGender`: `Female`, `Male`
- New properties on `User` (`RideShare.Domain/Identity/User.cs`):
  - `bool EidVerified { get; private set; }`
  - `EEidProvider? EidProvider { get; private set; }`
  - `DateTime? EidVerifiedAtUtc { get; private set; }`
  - `string? EidPersonalCodeHash { get; private set; }` (`varchar(64)`, nullable)
  - `EVerifiedGender? EidVerifiedGender { get; private set; }`
- Domain methods on `User`:
  - `MarkEidVerified(EEidProvider provider, string personalCodeHash, DateTime verifiedAtUtc, EVerifiedGender? verifiedGender)` — enforces invariants (non-empty 64-char hex hash, valid enum values, UTC timestamp, idempotent or rejects re-verification if already verified).
  - `ClearEidVerification()` — clears all five fields; called during `SoftDeleteAndAnonymizeAsync` in `AccountPrivacyService`.
- Database constraints (`AppDbContext` + EF Core migration):
  - Filtered unique index on `Users ("EidPersonalCodeHash")` where `"EidPersonalCodeHash" IS NOT NULL AND "IsDeleted" = false` (PostgreSQL partial unique index). This enforces one active verified account per person while allowing a deleted user to re-register and re-verify later.

#### GDPR Rights & Disclosure Boundaries

| Surface | `EidVerified` | `EidProvider` | `EidVerifiedAtUtc` | `EidVerifiedGender` | `EidPersonalCodeHash` |
| --- | --- | --- | --- | --- | --- |
| `PublicUserProfileModel` / Ride cards | Yes (badge) | No | No | **Never** | **Never** |
| `UserProfile` (authenticated owner) | Yes | Yes | Yes | Yes | **Never** |
| `AccountDataExportModel` (GDPR Art. 15/20) | Yes | Yes | Yes | Yes | **Never** |
| Account Deletion (`AccountPrivacyService`) | Cleared (`false`) | Cleared (`null`) | Cleared (`null`) | Cleared (`null`) | Cleared (`null`) |

---

### 3. Gender Claim for Women-Only Ride Enforcement

**Decision:** Derive and store `EVerifiedGender` (`Female` / `Male`) from the first digit of the verified Estonian `isikukood` during eID verification, strictly as private eligibility metadata.

#### Derivation Rule

Per Estonian standard EVS 585:2007, the first digit of `isikukood` encodes century of birth and legal sex:

- Odd (`1`, `3`, `5`, `7`) → `EVerifiedGender.Male`
- Even (`2`, `4`, `6`, `8`) → `EVerifiedGender.Female`
- Any other value (e.g., future/foreign format without sex encoding) → `null`

#### Privacy, Consent & Guardrail Semantics

1. **Transparent Consent Notice:** Before initiating eID verification, the UI clearly informs the user that RideShare extracts only their duplicate-prevention hash and legal-sex eligibility (used exclusively for Women-Only rides) and immediately discards their personal ID code and birth date.
2. **Non-Disclosure:** `EidVerifiedGender` is never displayed on public profiles, ride listings, or API responses to other users.
3. **Women-Only Enforcement (`#600`):**
   - Creating a `WomenOnly = true` offer/need or requesting/matching a `WomenOnly = true` ride requires `user.EidVerified && user.EidVerifiedGender == EVerifiedGender.Female`.
   - Ineligible users receive `403 Forbidden` (`ProblemDetails`) with a dedicated `ApiErrorCodes` constant (`WomenOnlyVerificationRequired`).
4. **`InstantBookVerifiedOnly` Integration (`#600`):**
   - Today, `InstantBookEligibilityHelper` checks `passengerInfo.EmailConfirmed` when `offer.InstantBookVerifiedOnly` is enabled.
   - In `#600`, upgrade `InstantBookVerifiedOnly` evaluation to require `passengerInfo.EmailConfirmed && passengerInfo.EidVerified` (returning a distinct ineligible reason `EidNotVerified` when email is confirmed but eID is not), ensuring drivers opting into "Verified passengers only" get genuine identity assurance.

---

### 4. API Flow, Session State & Security Controls

Expose a thin, authenticated controller `VerificationController` (`api/v1/Verification`, `[Authorize]`) delegating to `IEidVerificationService` in `RideShare.Application`:

#### Endpoints

1. **`POST /api/v1/Verification/eid/start`**
   - Request DTO (`StartEidVerificationRequest`, validated with `FluentValidation`):
     - `Provider`: `"SmartId" | "MobileId"` (`[OpenApiStringEnum(typeof(EEidProvider))]`)
     - `PersonalCode`: 11-digit Estonian `isikukood` validated for length, century/date plausibility, and mod-11 checksum.
     - `PhoneNumber`: required when `Provider == MobileId`, validated as E.164 (`+372...`).
   - Behavior:
     - Derive acting `userId` from `User.GetUserId()` (never from request body).
     - Reject with `409 Conflict` (`ApiErrorCodes.EidAlreadyVerified`) if user is already eID-verified.
     - Generate a cryptographically random 64-byte authentication challenge, compute its SHA-256 digest and 4-digit verification code per SK specification.
     - Call `IEidVerificationProvider.StartAuthenticationAsync(...)`.
     - Persist a short-lived `EidVerificationSession` row in PostgreSQL (`Id`, `UserId`, `Provider`, `ProviderSessionId`, `ChallengeHashBase64`, `VerificationCode`, `Status`, `CreatedAtUtc`, `ExpiresAtUtc` = `now + 180s`). Storing sessions in PostgreSQL avoids introducing Redis while remaining safe across restarts and multi-instance deployments.
   - Response (`200 OK`, `StartEidVerificationResponse`): `{ sessionId, verificationCode, expiresAtUtc, pollIntervalMs }`.

2. **`GET /api/v1/Verification/eid/status/{sessionId}`**
   - Behavior:
     - Look up session by `sessionId` **and** `UserId == User.GetUserId()` (return `404 Not Found` if missing or owned by another user — IDOR prevention).
     - If already terminal (`Verified`, `Expired`, `Cancelled`, `Failed`), return cached status without calling SK again.
     - If `utcNow >= ExpiresAtUtc`, mark `Expired` and return.
     - Poll `IEidVerificationProvider.PollAuthenticationAsync(session.ProviderSessionId, ...)`:
       - If still running → return `{ status: "Pending" }`.
       - If completed:
         1. Validate X.509 certificate chain against pinned SK trust anchors (environment-specific: Demo vs. Production) and verify signature over `ChallengeHash`.
         2. Verify Smart-ID certificate level is `QUALIFIED` (configurable only in Demo if needed).
         3. Extract `SERIALNUMBER` (`PNOEE-<isikukood>`) from the verified certificate subject — **never** trust the user-supplied `PersonalCode` alone.
         4. Compute `EidPersonalCodeHash` via HMAC-SHA256 and derive `EidVerifiedGender`.
         5. Inside a transaction, check for active duplicate `EidPersonalCodeHash` (and catch PostgreSQL unique constraint violation `23505` for concurrency safety). On conflict, mark session `Failed` (`DuplicateIdentity`) and return `409 Conflict` (`ApiErrorCodes.EidAlreadyLinked`).
         6. Call `user.MarkEidVerified(...)`, mark session `Verified`, save changes, and emit structured audit log.
   - Response (`200 OK`, `EidVerificationStatusResponse`): `{ status, failureReason?, eidVerified, eidProvider?, eidVerifiedAtUtc? }`.

#### Security, Rate Limiting & Audit Hygiene

- **Rate Limiting:** Add a dedicated ASP.NET Core rate-limiter policy (`eid-start`: e.g., 5 requests / 15 minutes per user; `eid-poll`: e.g., 60 requests / 5 minutes per user) to prevent Mobile-ID/Smart-ID push spam and SK transaction billing abuse.
- **Secret Hygiene:** Configure `EidVerification` options via `IOptions<EidVerificationOptions>` bound from `dotnet user-secrets` / environment variables (`Environment`, `RelyingPartyUuid`, `RelyingPartyName`, `SmartIdBaseUrl`, `MobileIdBaseUrl`, `IdentityHashPepper`). Add startup validation (`ValidateOnStart`) that fails fast if `Environment == "Production"` uses the demo UUID (`00000000-0000-0000-0000-000000000000`) or lacks a >= 32-byte `IdentityHashPepper`.
- **Audit Logging:** Log structured events (`EidVerificationStarted`, `EidVerificationSucceeded`, `EidVerificationFailed`, `EidVerificationDuplicateRejected`) containing `UserId`, `Provider`, `Outcome`, and `CorrelationId`. **Never** log `PersonalCode`, `PhoneNumber`, `EidPersonalCodeHash`, or raw certificates.
- **Session Cleanup:** Expired `EidVerificationSession` rows contain no PII (only random challenge hashes and provider session IDs) and are purged periodically (e.g., rows older than 24 hours) via a lightweight background cleanup or on-start sweep.

---

### 5. Sandbox & CI Testing Strategy

#### Automated CI & Local Verification (`dotnet test` / `verify.ps1`)

- Automated unit and integration tests **MUST NOT** call live external SK demo endpoints (eliminates network flakiness and supports offline/sandboxed CI).
- **Unit Tests (`RideShare.UnitTests`):**
  - Estonian `isikukood` format & mod-11 checksum validator (`FluentValidation`).
  - Gender prefix derivation (`1..8` and invalid inputs).
  - HMAC-SHA256 hashing determinism, country-prefix normalization, and pepper sensitivity.
  - `User.MarkEidVerified` / `User.ClearEidVerification` domain invariants.
  - X.509 certificate subject `PNOEE-` extraction and signature/chain validation using self-signed test fixtures.
- **Integration Tests (`RideShare.IntegrationTests`):**
  - Register a deterministic `FakeEidVerificationProvider` in `RideShareWebApplicationFactory` implementing `IEidVerificationProvider`.
  - Cover: Smart-ID happy path, Mobile-ID happy path, user refusal (`USER_REFUSED`), timeout (`TIMEOUT`), duplicate `isikukood` across two users (`409 Conflict`), cross-user session polling IDOR (`404 Not Found`), rate limiting (`429 Too Many Requests`), GDPR export inclusion (without hash), and account deletion clearing eID fields.

#### Local & Staging Sandbox Testing (SK ID Solutions Demo Environment)

SK ID Solutions provides free, contract-less demo environments for manual end-to-end testing:

- **Smart-ID Demo Endpoint:** `https://sid.demo.sk.ee/smart-id-rp/v2` (and v3 when enabled)
- **Mobile-ID Demo Endpoint:** `https://tsp.demo.sk.ee/mid-api`
- **Universal Demo RP Credentials (non-secret, public SK sandbox values):**
  - `RelyingPartyUuid`: `00000000-0000-0000-0000-000000000000`
  - `RelyingPartyName`: `DEMO`
- **Test Identities:** Use official SK demo test accounts documented in `SK-EID/smart-id-documentation` and `SK-EID/MID` (including Smart-ID Demo app on TestFlight/Android APK and SK's automated demo test numbers for success, user refusal, and timeout scenarios).
- **Local Configuration:** Developers set `EidVerification:Environment=Demo` and a local `EidVerification:IdentityHashPepper` via `dotnet user-secrets` in `backend/src/RideShare.API`.

## Consequences

- **Positive:**
  - Lowest long-term per-verification cost and minimal GDPR sub-processor footprint via direct SK ID Solutions integration.
  - Zero storage of raw Estonian personal ID codes (`isikukood`) while still enforcing database-level duplicate-account prevention via keyed HMAC-SHA256.
  - Women-Only rides (#596, #600) and `InstantBookVerifiedOnly` gain genuine identity-backed trust without exposing private gender metadata publicly.
  - Deterministic, fast, zero-network CI tests via `IEidVerificationProvider` + `FakeEidVerificationProvider`.
- **Negative / Mitigations:**
  - *Production onboarding lead time:* Going live requires signing a Relying Party agreement with SK ID Solutions. **Mitigation:** Build and verify `#599` and `#600` end-to-end against SK's contract-less demo environment and `FakeEidVerificationProvider` while commercial onboarding runs in parallel.
  - *Pepper rotation sensitivity:* Changing `IdentityHashPepper` invalidates duplicate detection against previously hashed accounts. **Mitigation:** Treat `IdentityHashPepper` as a long-lived immutable secret stored in managed secret storage with documented key-rotation procedure (if ever rotated, support dual-pepper lookup during migration).
  - *Estonian-only `isikukood` gender derivation:* Foreign Smart-ID users (LV/LT) use different personal-code formats (`LV` new codes do not encode sex). **Mitigation:** Only derive `EVerifiedGender` for `PNOEE-` certificates; leave `EidVerifiedGender = null` for non-Estonian formats.

## Approval Gate

Before moving `#599` (`[M13.2]`) and `#600` (`[M13.3]`) from `status:blocked` to `status:ready`, a human maintainer must record approval of:

1. Direct SK ID Solutions integration (vs. Dokobit / eID Easy).
2. Keyed HMAC-SHA256 personal-code hashing with no raw `isikukood` storage.
3. Deriving private `EidVerifiedGender` for Women-Only ride enforcement and upgrading `InstantBookVerifiedOnly` to require eID verification.
