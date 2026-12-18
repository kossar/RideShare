import React from "react";
import { act, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { afterEach, vi } from "vitest";
import App from "./App";
import { clearAuthState, EMPTY_AUTH, loadAuthState, saveAuthState } from "./helpers/authStorage";
import { AccountService } from "./services/AccountService";
import { BaseService } from "./services/BaseService";
import { RealtimeService } from "./services/RealtimeService";

vi.mock("./services/BaseService", async (importOriginal) => {
  const actual = await importOriginal<typeof import("./services/BaseService")>();
  return {
    ...actual,
    BaseService: {
      setUnauthorizedHandler: vi.fn(),
      setTokenRefreshHandler: vi.fn(),
      setConnectivityHandler: vi.fn(),
      getAll: vi.fn(),
      getPaged: vi.fn(),
      getResource: vi.fn(),
      getText: vi.fn(),
      get: vi.fn(),
      post: vi.fn(),
      put: vi.fn(),
      putResource: vi.fn(),
      patchResource: vi.fn(),
      delete: vi.fn(),
      deleteResource: vi.fn(),
    },
  };
});

const mockedGetAll = vi.mocked(BaseService.getAll);
const mockedGetPaged = vi.mocked(BaseService.getPaged);
const mockedGetResource = vi.mocked(BaseService.getResource);
const mockedSetTokenRefreshHandler = vi.mocked(BaseService.setTokenRefreshHandler);

beforeEach(() => {
  vi.clearAllMocks();
  mockedGetAll.mockResolvedValue({
    ok: true,
    statusCode: 200,
    data: [],
  });
  mockedGetPaged.mockResolvedValue({
    ok: true,
    statusCode: 200,
    data: { items: [], page: 1, pageSize: 10, totalCount: 0, totalPages: 0 },
  });
  mockedGetResource.mockResolvedValue({
    ok: true,
    statusCode: 200,
    data: { items: [], unreadCount: 0 },
  });
});

afterEach(async () => {
  await RealtimeService.reset();
  clearAuthState();
  vi.restoreAllMocks();
});

test("renders RideShare app shell without crashing", async () => {
  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  await waitFor(() => expect(mockedGetAll).toHaveBeenCalled(), { timeout: 5000 });
});

test("token refresh handler distinguishes transient network/5xx errors from terminal rejections and preserves auth storage", async () => {
  saveAuthState(
    {
      token: "expired-jwt",
      refreshToken: "valid-rt",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  const refreshSpy = vi
    .spyOn(AccountService, "refreshToken")
    .mockResolvedValueOnce({
      ok: false,
      statusCode: 0,
      messages: ["Server is unreachable."],
    })
    .mockResolvedValueOnce({
      ok: false,
      statusCode: 503,
      messages: ["Service Unavailable"],
    })
    .mockResolvedValueOnce({
      ok: false,
      statusCode: 401,
      messages: ["Invalid refresh token"],
    })
    .mockResolvedValueOnce({
      ok: false,
      statusCode: 400,
      messages: ["Bad Request"],
    })
    .mockResolvedValueOnce({
      ok: true,
      statusCode: 200,
      data: {
        token: "fresh-jwt",
        refreshToken: "rotated-rt",
        expiresAt: "2026-12-13T12:00:00Z",
        userId: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        roles: [],
      },
    });

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  const refreshHandlerCalls = mockedSetTokenRefreshHandler.mock.calls;
  const refreshHandler = refreshHandlerCalls[refreshHandlerCalls.length - 1]?.[0];
  expect(refreshHandler).toBeDefined();

  // Transient network failure -> transient_error, stored refreshToken preserved
  await expect(refreshHandler!()).resolves.toEqual({ status: "transient_error" });
  expect(loadAuthState().refreshToken).toBe("valid-rt");

  // Transient 503 failure -> transient_error, stored refreshToken preserved
  await expect(refreshHandler!()).resolves.toEqual({ status: "transient_error" });
  expect(loadAuthState().refreshToken).toBe("valid-rt");

  // Terminal 401 & 400 -> rejected
  await expect(refreshHandler!()).resolves.toEqual({ status: "rejected" });
  await expect(refreshHandler!()).resolves.toEqual({ status: "rejected" });

  // Successful refresh -> refreshed token + updated auth storage
  await act(async () => {
    await expect(refreshHandler!()).resolves.toEqual({ status: "refreshed", token: "fresh-jwt" });
  });
  expect(loadAuthState()).toMatchObject({
    token: "fresh-jwt",
    refreshToken: "rotated-rt",
  });
  expect(refreshSpy).toHaveBeenCalledTimes(5);
});

test("discards in-flight token refresh response when auth state is cleared before refresh resolves", async () => {
  const user = userEvent.setup();
  saveAuthState(
    {
      token: "expired-jwt",
      refreshToken: "valid-rt",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  let resolveRefresh!: (value: Awaited<ReturnType<typeof AccountService.refreshToken>>) => void;
  vi.spyOn(AccountService, "refreshToken").mockImplementation(
    () =>
      new Promise((resolve) => {
        resolveRefresh = resolve;
      })
  );
  vi.spyOn(AccountService, "logout").mockResolvedValue({ ok: true, statusCode: 204 });

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  const refreshHandlerCalls = mockedSetTokenRefreshHandler.mock.calls;
  const refreshHandler = refreshHandlerCalls[refreshHandlerCalls.length - 1]?.[0];
  expect(refreshHandler).toBeDefined();

  const refreshPromise = refreshHandler!();
  await waitFor(() => expect(AccountService.refreshToken).toHaveBeenCalledWith("valid-rt"));

  // User logs out while AccountService.refreshToken is still pending
  await user.click(screen.getByRole("button", { name: /Kasutaja menüü/i }));
  await user.click(screen.getByRole("menuitem", { name: /Logi välja/i }));
  expect(loadAuthState()).toEqual(EMPTY_AUTH);

  // In-flight refresh resolves with a new token; it must be discarded
  await act(async () => {
    resolveRefresh({
      ok: true,
      statusCode: 200,
      data: {
        token: "resurrected-jwt",
        refreshToken: "resurrected-rt",
        expiresAt: "2026-12-13T12:00:00Z",
        userId: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        roles: [],
      },
    });
    await expect(refreshPromise).resolves.toEqual({ status: "aborted" });
  });

  expect(loadAuthState()).toEqual(EMPTY_AUTH);
  expect(screen.queryByRole("button", { name: /Kasutaja menüü/i })).not.toBeInTheDocument();
  expect(screen.getAllByRole("link", { name: /Logi sisse/i }).length).toBeGreaterThan(0);
});

test("discards in-flight token refresh result when session is replaced by a new login before refresh resolves", async () => {
  const user = userEvent.setup();
  saveAuthState(
    {
      token: "user1-expired-jwt",
      refreshToken: "user1-rt",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  let resolveRefresh!: (value: Awaited<ReturnType<typeof AccountService.refreshToken>>) => void;
  vi.spyOn(AccountService, "refreshToken").mockImplementation(
    () =>
      new Promise((resolve) => {
        resolveRefresh = resolve;
      })
  );
  vi.spyOn(AccountService, "logout").mockResolvedValue({ ok: true, statusCode: 204 });
  vi.spyOn(AccountService, "login").mockResolvedValue({
    token: "user2-jwt",
    refreshToken: "user2-rt",
    firstname: "Jüri",
    lastname: "Kask",
  });

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  const refreshHandlerCalls = mockedSetTokenRefreshHandler.mock.calls;
  const refreshHandler = refreshHandlerCalls[refreshHandlerCalls.length - 1]?.[0];
  expect(refreshHandler).toBeDefined();

  // First refresh resolves with 200 OK after User 2 logged in
  const refreshPromise = refreshHandler!();
  await waitFor(() => expect(AccountService.refreshToken).toHaveBeenCalledWith("user1-rt"));

  await user.click(screen.getByRole("button", { name: /Kasutaja menüü/i }));
  await user.click(screen.getByRole("menuitem", { name: /Logi välja/i }));
  await user.click(screen.getAllByRole("link", { name: /Logi sisse/i })[0]);
  await user.type(await screen.findByLabelText(/E-mail/i), "juri@rideshare.ee");
  await user.type(screen.getByLabelText(/Parool/i), "Password1!");
  await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

  await waitFor(() =>
    expect(loadAuthState()).toMatchObject({
      token: "user2-jwt",
      refreshToken: "user2-rt",
      firstname: "Jüri",
      lastname: "Kask",
    })
  );

  await act(async () => {
    resolveRefresh({
      ok: true,
      statusCode: 200,
      data: {
        token: "user1-fresh-jwt",
        refreshToken: "user1-rotated-rt",
        expiresAt: "2026-12-13T12:00:00Z",
        userId: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        roles: [],
      },
    });
    await expect(refreshPromise).resolves.toEqual({ status: "aborted" });
  });

  expect(loadAuthState()).toMatchObject({
    token: "user2-jwt",
    refreshToken: "user2-rt",
    firstname: "Jüri",
    lastname: "Kask",
  });

  // Also test terminal 401 from an old refresh does not trigger rejection for the replacement session
  let resolveSecondRefresh!: (
    value: Awaited<ReturnType<typeof AccountService.refreshToken>>
  ) => void;
  vi.mocked(AccountService.refreshToken).mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        resolveSecondRefresh = resolve;
      })
  );

  const secondRefreshPromise = refreshHandler!();
  await waitFor(() => expect(AccountService.refreshToken).toHaveBeenLastCalledWith("user2-rt"));

  await user.click(screen.getByRole("button", { name: /Kasutaja menüü/i }));
  await user.click(screen.getByRole("menuitem", { name: /Logi välja/i }));

  await act(async () => {
    resolveSecondRefresh({
      ok: false,
      statusCode: 401,
      messages: ["Invalid refresh token"],
    });
    await expect(secondRefreshPromise).resolves.toEqual({ status: "aborted" });
  });

  expect(loadAuthState()).toEqual(EMPTY_AUTH);
});

test("wires RealtimeService refresh and unauthorized handlers with single-flight recovery and clears auth on terminal rejection", async () => {
  const expiredExp = Math.floor(Date.now() / 1000) - 60;
  const validExp = Math.floor(Date.now() / 1000) + 900;
  const expiredJwt = `hdr.${window.btoa(JSON.stringify({ nameid: "user-1", exp: expiredExp }))}.sig`;
  const freshJwt = `hdr.${window.btoa(JSON.stringify({ nameid: "user-1", exp: validExp }))}.sig`;

  saveAuthState(
    {
      token: expiredJwt,
      refreshToken: "valid-rt",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  const setRtRefreshSpy = vi.spyOn(RealtimeService, "setTokenRefreshHandler");
  const setRtUnauthorizedSpy = vi.spyOn(RealtimeService, "setUnauthorizedHandler");

  let resolveRefresh!: (value: Awaited<ReturnType<typeof AccountService.refreshToken>>) => void;
  const refreshSpy = vi.spyOn(AccountService, "refreshToken").mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        resolveRefresh = resolve;
      })
  );

  const { unmount } = render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();

  const baseRefreshHandler =
    mockedSetTokenRefreshHandler.mock.calls[
      mockedSetTokenRefreshHandler.mock.calls.length - 1
    ]?.[0];
  const rtRefreshHandler = setRtRefreshSpy.mock.calls[setRtRefreshSpy.mock.calls.length - 1]?.[0];
  const rtUnauthorizedHandler =
    setRtUnauthorizedSpy.mock.calls[setRtUnauthorizedSpy.mock.calls.length - 1]?.[0];

  expect(baseRefreshHandler).toBeDefined();
  expect(rtRefreshHandler).toBeDefined();
  expect(rtUnauthorizedHandler).toBeDefined();

  // Concurrent BaseService and RealtimeService refresh attempts share one in-flight AccountService.refreshToken call
  const pBase = baseRefreshHandler!();
  const pRt = rtRefreshHandler!();
  await waitFor(() => expect(refreshSpy).toHaveBeenCalledTimes(1));

  await act(async () => {
    resolveRefresh({
      ok: true,
      statusCode: 200,
      data: {
        token: freshJwt,
        refreshToken: "rotated-rt",
        expiresAt: "2026-12-16T12:00:00Z",
        userId: "user-1",
        firstName: "Mari",
        lastName: "Tamm",
        roles: [],
      },
    });
    await expect(Promise.all([pBase, pRt])).resolves.toEqual([
      { status: "refreshed", token: freshJwt },
      { status: "refreshed", token: freshJwt },
    ]);
  });

  expect(loadAuthState()).toMatchObject({
    token: freshJwt,
    refreshToken: "rotated-rt",
  });

  // Terminal rejection from RealtimeService refresh flow clears auth state via registered unauthorized handler
  refreshSpy.mockResolvedValueOnce({
    ok: false,
    statusCode: 401,
    messages: ["Invalid refresh token"],
  });
  await expect(rtRefreshHandler!()).resolves.toEqual({ status: "rejected" });

  act(() => {
    rtUnauthorizedHandler!();
  });

  expect(loadAuthState()).toEqual(EMPTY_AUTH);
  expect(screen.queryByRole("button", { name: /Kasutaja menüü/i })).not.toBeInTheDocument();
  expect(screen.getAllByRole("link", { name: /Logi sisse/i }).length).toBeGreaterThan(0);

  unmount();
  expect(setRtRefreshSpy).toHaveBeenLastCalledWith(undefined);
  expect(setRtUnauthorizedSpy).toHaveBeenLastCalledWith(undefined);
});

test("aborts stale-session 401 refresh and ignores stale unauthorized callbacks after logout and login as another user", async () => {
  const user = userEvent.setup();
  saveAuthState(
    {
      token: "userA-jwt",
      refreshToken: "userA-rt",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  const refreshSpy = vi.spyOn(AccountService, "refreshToken");
  vi.spyOn(AccountService, "logout").mockResolvedValue({ ok: true, statusCode: 204 });
  vi.spyOn(AccountService, "login").mockResolvedValue({
    token: "userB-jwt",
    refreshToken: "userB-rt",
    firstname: "Jüri",
    lastname: "Kask",
  });

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  const refreshHandler =
    mockedSetTokenRefreshHandler.mock.calls[
      mockedSetTokenRefreshHandler.mock.calls.length - 1
    ]?.[0];
  const mockedSetUnauthorizedHandler = vi.mocked(BaseService.setUnauthorizedHandler);
  const unauthorizedHandler =
    mockedSetUnauthorizedHandler.mock.calls[
      mockedSetUnauthorizedHandler.mock.calls.length - 1
    ]?.[0];
  expect(refreshHandler).toBeDefined();
  expect(unauthorizedHandler).toBeDefined();

  // Log out User A
  await user.click(screen.getByRole("button", { name: /Kasutaja menüü/i }));
  await user.click(screen.getByRole("menuitem", { name: /Logi välja/i }));
  expect(loadAuthState()).toEqual(EMPTY_AUTH);

  // Delayed 401 from User A while logged out -> aborted, no refresh call
  await expect(refreshHandler!("userA-jwt")).resolves.toEqual({ status: "aborted" });
  expect(refreshSpy).not.toHaveBeenCalled();

  // Log in as User B
  await user.click(screen.getAllByRole("link", { name: /Logi sisse/i })[0]);
  await user.type(await screen.findByLabelText(/E-mail/i), "juri@rideshare.ee");
  await user.type(screen.getByLabelText(/Parool/i), "Password1!");
  await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

  await waitFor(() =>
    expect(loadAuthState()).toMatchObject({
      token: "userB-jwt",
      refreshToken: "userB-rt",
      firstname: "Jüri",
      lastname: "Kask",
    })
  );

  // Delayed 401 from User A after User B logged in -> aborted without refreshing User B or clearing auth
  await expect(refreshHandler!("userA-jwt")).resolves.toEqual({ status: "aborted" });
  expect(refreshSpy).not.toHaveBeenCalled();

  // Stale unauthorized callback for User A's token -> ignored, User B remains signed in
  act(() => {
    unauthorizedHandler!("userA-jwt");
  });
  expect(loadAuthState()).toMatchObject({
    token: "userB-jwt",
    refreshToken: "userB-rt",
    firstname: "Jüri",
    lastname: "Kask",
  });
  expect(screen.getByRole("button", { name: /Kasutaja menüü/i })).toBeInTheDocument();
});

test("reuses active refreshed token for late 401s from the same session without re-refreshing, then clears tracking on logout", async () => {
  const user = userEvent.setup();
  saveAuthState(
    {
      token: "userA-jwt-1",
      refreshToken: "userA-rt-1",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  const refreshSpy = vi.spyOn(AccountService, "refreshToken").mockResolvedValueOnce({
    ok: true,
    statusCode: 200,
    data: {
      token: "userA-jwt-2",
      refreshToken: "userA-rt-2",
      expiresAt: "2026-12-16T12:00:00Z",
      userId: "user-1",
      firstName: "Mari",
      lastName: "Tamm",
      roles: [],
    },
  });
  vi.spyOn(AccountService, "logout").mockResolvedValue({ ok: true, statusCode: 204 });
  vi.spyOn(AccountService, "login").mockResolvedValue({
    token: "userB-jwt",
    refreshToken: "userB-rt",
    firstname: "Jüri",
    lastname: "Kask",
  });

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  const refreshHandler =
    mockedSetTokenRefreshHandler.mock.calls[
      mockedSetTokenRefreshHandler.mock.calls.length - 1
    ]?.[0];
  expect(refreshHandler).toBeDefined();

  // First 401 with userA-jwt-1 refreshes to userA-jwt-2
  await act(async () => {
    await expect(refreshHandler!("userA-jwt-1")).resolves.toEqual({
      status: "refreshed",
      token: "userA-jwt-2",
    });
  });
  expect(refreshSpy).toHaveBeenCalledTimes(1);

  // Late 401 from another request in the same session carrying userA-jwt-1 reuses userA-jwt-2
  await expect(refreshHandler!("userA-jwt-1")).resolves.toEqual({
    status: "refreshed",
    token: "userA-jwt-2",
  });
  expect(refreshSpy).toHaveBeenCalledTimes(1);

  // After logout + login as User B, neither userA-jwt-1 nor userA-jwt-2 can refresh or reuse User B's token
  await user.click(screen.getByRole("button", { name: /Kasutaja menüü/i }));
  await user.click(screen.getByRole("menuitem", { name: /Logi välja/i }));
  await user.click(screen.getAllByRole("link", { name: /Logi sisse/i })[0]);
  await user.type(await screen.findByLabelText(/E-mail/i), "juri@rideshare.ee");
  await user.type(screen.getByLabelText(/Parool/i), "Password1!");
  await user.click(screen.getByRole("button", { name: /Logi sisse/i }));

  await waitFor(() => expect(loadAuthState().token).toBe("userB-jwt"));

  await expect(refreshHandler!("userA-jwt-1")).resolves.toEqual({ status: "aborted" });
  await expect(refreshHandler!("userA-jwt-2")).resolves.toEqual({ status: "aborted" });
  expect(refreshSpy).toHaveBeenCalledTimes(1);
});

test("silent JWT refresh for the same user does not tear down App shell RealtimeService subscriptions", async () => {
  const makeJwt = (userId: string, jti: string) =>
    `hdr.${window.btoa(JSON.stringify({ nameid: userId, exp: Math.floor(Date.now() / 1000) + 900, jti }))}.sig`;

  const jwtInitial = makeJwt("user-1", "initial");
  const jwtRefreshed = makeJwt("user-1", "refreshed");

  saveAuthState(
    {
      token: jwtInitial,
      refreshToken: "valid-rt-1",
      firstname: "Mari",
      lastname: "Tamm",
    },
    true
  );

  vi.spyOn(AccountService, "refreshToken").mockResolvedValueOnce({
    ok: true,
    statusCode: 200,
    data: {
      token: jwtRefreshed,
      refreshToken: "valid-rt-2",
      expiresAt: "2026-12-18T12:00:00Z",
      userId: "user-1",
      firstName: "Mari",
      lastName: "Tamm",
      roles: [],
    },
  });

  const subscribeSpy = vi.spyOn(RealtimeService, "subscribeNotifications");

  render(
    <MemoryRouter>
      <App />
    </MemoryRouter>
  );

  expect(await screen.findByRole("main")).toBeInTheDocument();
  await waitFor(() => expect(subscribeSpy).toHaveBeenCalledTimes(2));

  const refreshHandler =
    mockedSetTokenRefreshHandler.mock.calls[
      mockedSetTokenRefreshHandler.mock.calls.length - 1
    ]?.[0];
  expect(refreshHandler).toBeDefined();

  // Trigger silent JWT refresh for the same user -> updates auth.token in App state
  await act(async () => {
    await expect(refreshHandler!()).resolves.toEqual({
      status: "refreshed",
      token: jwtRefreshed,
    });
  });

  expect(loadAuthState().token).toBe(jwtRefreshed);
  // ResponsiveAppBar and NotificationBell must keep their existing subscriptions without unsubscribing/resubscribing
  expect(subscribeSpy).toHaveBeenCalledTimes(2);
});
