const DEFAULT_API_BASE_URL = "https://localhost:44377/api/";

export function resolveApiBaseUrl(rawUrl?: string): string {
  const trimmed = rawUrl?.trim();
  if (!trimmed) {
    return DEFAULT_API_BASE_URL;
  }
  return trimmed.endsWith("/") ? trimmed : `${trimmed}/`;
}

export function resolveRealtimeHubUrl(apiBaseUrl = ApiBaseUrl): string {
  const normalized = resolveApiBaseUrl(apiBaseUrl);
  const baseRoot = normalized.replace(/\/api\/?$/i, "/");
  const prefix = baseRoot.endsWith("/") ? baseRoot : `${baseRoot}/`;
  return `${prefix}hubs/rides`;
}

export function resolveAssetUrl(url?: string | null, apiBaseUrl = ApiBaseUrl): string | undefined {
  const trimmed = url?.trim();
  if (!trimmed) {
    return undefined;
  }
  if (/^https?:\/\//i.test(trimmed)) {
    return trimmed;
  }
  if (!trimmed.startsWith("/") || trimmed.startsWith("//")) {
    return undefined;
  }
  const normalizedBase = resolveApiBaseUrl(apiBaseUrl);
  if (/^https?:\/\//i.test(normalizedBase)) {
    try {
      const origin = new URL(normalizedBase).origin;
      return `${origin}${trimmed}`;
    } catch {
      return trimmed;
    }
  }
  return trimmed;
}

export const ApiBaseUrl = resolveApiBaseUrl(import.meta.env.VITE_API_BASE_URL);
export const RealtimeHubUrl = resolveRealtimeHubUrl(ApiBaseUrl);

export const CVersion = "v1/";
export const CApiBaseUrl = ApiBaseUrl + CVersion;
export const CLogin = "Account/Login";
export const CRegister = "Account/Register";
export const CRefresh = "Account/Refresh";
export const CLogout = "Account/Logout";
export const CAccountSessions = "Account/Sessions";
export const CProfile = "Account/Profile";
export const CAccountAvatar = "Account/Avatar";
export const CChangePassword = "Account/ChangePassword";
export const CForgotPassword = "Account/ForgotPassword";
export const CResetPassword = "Account/ResetPassword";
export const CConfirmEmail = "Account/ConfirmEmail";
export const CResendConfirmationEmail = "Account/ResendConfirmationEmail";
export const CAccountBlocks = "Account/Blocks";
export const CAccountExportData = "Account/ExportData";

export const CTransportNeeds = "TransportNeeds";
export const CTransportOffers = "TransportOffers";
export const CTransports = "Transports";
export const CTripShares = "TripShares";
export const CTransportAds = "Transports/Latest?count=";
export const CLocations = "Locations";
export const CGeocode = "Locations/geocode";
export const CVehicles = "Vehicles";
export const CFaq = "Faq";
export const CNotifications = "Notifications";
export const CAlerts = "Alerts";
export const CReviews = "Reviews";
export const CReports = "Reports";
export const CAdmin = "Admin";
export const CUsers = "Users";
