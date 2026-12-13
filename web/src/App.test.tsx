import React from "react";
import { act, render, screen, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { afterEach, vi } from "vitest";
import App from "./App";
import { clearAuthState, loadAuthState, saveAuthState } from "./helpers/authStorage";
import { AccountService } from "./services/AccountService";
import { BaseService } from "./services/BaseService";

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

afterEach(() => {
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
