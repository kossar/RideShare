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
        firstname: typeof parsed.firstname === "string" ? parsed.firstname : "",
        lastname: typeof parsed.lastname === "string" ? parsed.lastname : "",
      };
    }
  } catch {
    // Corrupted storage should never crash app boot
  }

  return EMPTY_AUTH;
}

export function saveAuthState(auth: IAuth, rememberMe = true): void {
  try {
    window.localStorage.removeItem(AUTH_STORAGE_KEY);
    window.sessionStorage.removeItem(AUTH_STORAGE_KEY);

    if (auth.token) {
      const storage = rememberMe ? window.localStorage : window.sessionStorage;
      storage.setItem(AUTH_STORAGE_KEY, JSON.stringify(auth));
    }
  } catch {
    // Ignore storage quota or private-mode errors
  }
}

export function clearAuthState(): void {
  saveAuthState(EMPTY_AUTH);
}
