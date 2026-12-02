const DEFAULT_API_BASE_URL = "https://localhost:44377/api/";

export function resolveApiBaseUrl(rawUrl?: string): string {
  const trimmed = rawUrl?.trim();
  if (!trimmed) {
    return DEFAULT_API_BASE_URL;
  }
  return trimmed.endsWith("/") ? trimmed : `${trimmed}/`;
}

// TODO(#20): Rename REACT_APP_API_BASE_URL -> VITE_API_BASE_URL during Vite migration
export const ApiBaseUrl = resolveApiBaseUrl(process.env.REACT_APP_API_BASE_URL);

export const CVersion = "v1/";
export const CApiBaseUrl = ApiBaseUrl + CVersion;
export const CLogin = "Account/Login";
export const CRegister = "Account/Register";

export const CTransportNeeds = "TransportNeeds";
export const CTransportOffers = "TransportOffers";
export const CTransports = "Transports";
export const CTransportAds = "Transports/Latest?count=";
