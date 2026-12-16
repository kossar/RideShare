import { IAuth } from "../types/IAuth";

const AUTH_STORAGE_KEY = "rideshare_auth";

export const EMPTY_AUTH: IAuth = {
  token: null,
  firstname: "",
  lastname: "",
};

export function loadAuthState(): IAuth {
  try {
    const raw =
      window.localStorage.getItem(AUTH_STORAGE_KEY) ??
      window.sessionStorage.getItem(AUTH_STORAGE_KEY);
    if (!raw) {
      return EMPTY_AUTH;
    }

    const parsed = JSON.parse(raw) as Partial<IAuth>;
    if (typeof parsed.token === "string" && parsed.token.length > 0) {
      return {
        token: parsed.token,
        ...(typeof parsed.refreshToken === "string" && parsed.refreshToken.length > 0
          ? { refreshToken: parsed.refreshToken }
          : {}),
        firstname: typeof parsed.firstname === "string" ? parsed.firstname : "",
        lastname: typeof parsed.lastname === "string" ? parsed.lastname : "",
      };
    }
  } catch {
    // Corrupted storage should never crash app boot
  }

  return EMPTY_AUTH;
}

export function isRememberMeEnabled(): boolean {
  try {
    if (window.localStorage.getItem(AUTH_STORAGE_KEY)) {
      return true;
    }
    if (window.sessionStorage.getItem(AUTH_STORAGE_KEY)) {
      return false;
    }
  } catch {
    // Ignore storage access errors
  }
  return true;
}

export function saveAuthState(auth: IAuth, rememberMe?: boolean): void {
  try {
    const shouldRemember = rememberMe ?? isRememberMeEnabled();
    window.localStorage.removeItem(AUTH_STORAGE_KEY);
    window.sessionStorage.removeItem(AUTH_STORAGE_KEY);

    if (auth.token) {
      const storage = shouldRemember ? window.localStorage : window.sessionStorage;
      storage.setItem(AUTH_STORAGE_KEY, JSON.stringify(auth));
    }
  } catch {
    // Ignore storage quota or private-mode errors
  }
}

export function clearAuthState(): void {
  saveAuthState(EMPTY_AUTH);
}

const ROLE_CLAIM_URI = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
const NAME_IDENTIFIER_CLAIM_URI =
  "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier";

function parseJwtPayload(token: string | null | undefined): Record<string, unknown> | null {
  if (!token) return null;
  try {
    const parts = token.split(".");
    if (parts.length < 2) return null;
    const base64 = parts[1].replace(/-/g, "+").replace(/_/g, "/");
    const padded = base64.padEnd(base64.length + ((4 - (base64.length % 4)) % 4), "=");
    return JSON.parse(window.atob(padded)) as Record<string, unknown>;
  } catch {
    return null;
  }
}

export function getUserIdFromToken(token: string | null | undefined): string | null {
  const payload = parseJwtPayload(token);
  if (!payload) return null;
  const rawId = payload[NAME_IDENTIFIER_CLAIM_URI] ?? payload.nameid ?? payload.sub;
  return typeof rawId === "string" && rawId.length > 0 ? rawId : null;
}

export function isJwtExpired(token: string | null | undefined, skewMs = 0): boolean {
  const payload = parseJwtPayload(token);
  if (!payload || typeof payload.exp !== "number" || !Number.isFinite(payload.exp)) {
    return false;
  }
  return payload.exp * 1000 <= Date.now() + skewMs;
}

export function isAdminToken(token: string | null | undefined): boolean {
  const payload = parseJwtPayload(token);
  if (!payload) return false;
  const rawRole = payload[ROLE_CLAIM_URI] ?? payload.role ?? payload.roles;
  if (typeof rawRole === "string") {
    return rawRole === "Admin";
  }
  if (Array.isArray(rawRole)) {
    return rawRole.includes("Admin");
  }
  return false;
}
