import {
  clearAuthState,
  EMPTY_AUTH,
  getUserIdFromToken,
  isJwtExpired,
  loadAuthState,
  saveAuthState,
} from "./authStorage";

describe("authStorage", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
  });

  it("returns empty auth when nothing is stored", () => {
    expect(loadAuthState()).toEqual(EMPTY_AUTH);
  });

  it("persists to localStorage when rememberMe is true and sessionStorage when false", () => {
    const auth = { token: "jwt-123", firstname: "Ott", lastname: "Kossar" };

    saveAuthState(auth, true);
    expect(loadAuthState()).toEqual(auth);
    expect(window.localStorage.getItem("rideshare_auth")).not.toBeNull();
    expect(window.sessionStorage.getItem("rideshare_auth")).toBeNull();

    saveAuthState(auth, false);
    expect(loadAuthState()).toEqual(auth);
    expect(window.localStorage.getItem("rideshare_auth")).toBeNull();
    expect(window.sessionStorage.getItem("rideshare_auth")).not.toBeNull();

    clearAuthState();
    expect(loadAuthState()).toEqual(EMPTY_AUTH);
  });

  it("preserves sessionStorage target when saving updated auth without rememberMe flag", () => {
    const initial = { token: "jwt-123", firstname: "Ott", lastname: "Kossar" };
    saveAuthState(initial, false);
    expect(window.sessionStorage.getItem("rideshare_auth")).not.toBeNull();
    expect(window.localStorage.getItem("rideshare_auth")).toBeNull();

    const updated = { token: "jwt-123", firstname: "Ott-Updated", lastname: "Kossar" };
    saveAuthState(updated);
    expect(window.sessionStorage.getItem("rideshare_auth")).toContain("Ott-Updated");
    expect(window.localStorage.getItem("rideshare_auth")).toBeNull();
  });

  it("handles corrupted storage gracefully", () => {
    window.localStorage.setItem("rideshare_auth", "{not-valid-json");
    expect(loadAuthState()).toEqual(EMPTY_AUTH);
  });

  it("persists and restores refreshToken when provided", () => {
    const auth = {
      token: "jwt-123",
      refreshToken: "rt-secret-456",
      firstname: "Ott",
      lastname: "Kossar",
    };

    saveAuthState(auth, true);
    expect(loadAuthState()).toEqual(auth);

    clearAuthState();
    expect(loadAuthState()).toEqual(EMPTY_AUTH);
  });

  it("extracts user id from JWT claims and handles malformed tokens", () => {
    const payload = window.btoa(
      JSON.stringify({
        "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier": "user-123",
      })
    );
    expect(getUserIdFromToken(`hdr.${payload}.sig`)).toBe("user-123");
    expect(getUserIdFromToken("not-a-jwt")).toBeNull();
    expect(getUserIdFromToken(null)).toBeNull();
  });

  it("checks JWT expiration from exp claim and treats missing or malformed exp as non-expired", () => {
    const nowSec = Math.floor(Date.now() / 1000);
    const expiredToken = `hdr.${window.btoa(JSON.stringify({ exp: nowSec - 5 }))}.sig`;
    const validToken = `hdr.${window.btoa(JSON.stringify({ exp: nowSec + 300 }))}.sig`;
    const noExpToken = `hdr.${window.btoa(JSON.stringify({ nameid: "u-1" }))}.sig`;

    expect(isJwtExpired(expiredToken)).toBe(true);
    expect(isJwtExpired(validToken)).toBe(false);
    expect(isJwtExpired(validToken, 400_000)).toBe(true);
    expect(isJwtExpired(noExpToken)).toBe(false);
    expect(isJwtExpired("not-a-jwt")).toBe(false);
    expect(isJwtExpired(null)).toBe(false);
  });
});
