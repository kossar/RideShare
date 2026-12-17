import Axios, { AxiosAdapter, AxiosError, AxiosHeaders } from "axios";
import { afterEach, vi } from "vitest";
import { clearAuthState, EMPTY_AUTH, loadAuthState, saveAuthState } from "../helpers/authStorage";
import { setAppLanguage } from "../i18n";
import { AccountService } from "./AccountService";
import {
  BaseService,
  isEmailVerificationRequiredError,
  isScheduleConflictError,
  isTerminalRefreshFailure,
} from "./BaseService";

describe("BaseService error handling", () => {
  afterEach(async () => {
    BaseService.setConnectivityHandler(undefined);
    BaseService.setTokenRefreshHandler(undefined);
    BaseService.setUnauthorizedHandler(undefined);
    clearAuthState();
    await setAppLanguage("et");
  });

  it("returns localized structured error response without crashing on network failure", async () => {
    const postSpy = vi
      .spyOn(
        (BaseService as unknown as { axios: { post: (...args: unknown[]) => Promise<unknown> } })
          .axios,
        "post"
      )
      .mockRejectedValue(new Error("Network Error"));

    await setAppLanguage("et");
    const etResult = await BaseService.post({ email: "a@b.ee" }, "Account/Login");
    expect(etResult.ok).toBe(false);
    expect(etResult.statusCode).toBe(0);
    expect(etResult.messages).toEqual([
      "Server ei ole kättesaadav. Kontrolli oma ühendust ja proovi uuesti.",
    ]);

    await setAppLanguage("en");
    const enResult = await BaseService.post({ email: "a@b.ee" }, "Account/Login");
    expect(enResult.ok).toBe(false);
    expect(enResult.statusCode).toBe(0);
    expect(enResult.messages).toEqual([
      "Server is unreachable. Please check your connection and try again.",
    ]);

    postSpy.mockRestore();
  });

  it("extracts ProblemDetails title when API returns RFC 7807 error", async () => {
    const getSpy = vi
      .spyOn(
        (BaseService as unknown as { axios: { get: (...args: unknown[]) => Promise<unknown> } })
          .axios,
        "get"
      )
      .mockRejectedValueOnce({
        response: {
          status: 429,
          statusText: "Too Many Requests",
          data: { title: "Too many requests. Please try again later." },
        },
      });

    const result = await BaseService.getAll("TransportOffers");

    expect(result.ok).toBe(false);
    expect(result.statusCode).toBe(429);
    expect(result.messages).toEqual(["Too many requests. Please try again later."]);
    getSpy.mockRestore();
  });

  it("extracts ProblemDetails error code for 403 email_verification_required", async () => {
    const postSpy = vi
      .spyOn(
        (BaseService as unknown as { axios: { post: (...args: unknown[]) => Promise<unknown> } })
          .axios,
        "post"
      )
      .mockRejectedValueOnce({
        response: {
          status: 403,
          statusText: "Forbidden",
          data: {
            title: "You must verify your email address before posting a ride offer.",
            code: "email_verification_required",
          },
        },
      });

    const result = await BaseService.post({}, "TransportOffers", "jwt-123");

    expect(result.ok).toBe(false);
    expect(result.statusCode).toBe(403);
    expect(result.errorCode).toBe("email_verification_required");
    expect(isEmailVerificationRequiredError(result)).toBe(true);
    expect(isEmailVerificationRequiredError({ statusCode: 403, errorCode: "forbidden" })).toBe(
      false
    );
    expect(isScheduleConflictError({ statusCode: 409, errorCode: "schedule_conflict" })).toBe(true);
    expect(isScheduleConflictError({ statusCode: 409, errorCode: "already_accepted" })).toBe(false);
    postSpy.mockRestore();
  });

  it("forwards AbortSignal and returns aborted response on canceled requests", async () => {
    const controller = new AbortController();
    const getSpy = vi
      .spyOn(
        (BaseService as unknown as { axios: { get: (...args: unknown[]) => Promise<unknown> } })
          .axios,
        "get"
      )
      .mockRejectedValueOnce({ code: "ERR_CANCELED" });

    controller.abort();
    const result = await BaseService.getAll("TransportOffers", "jwt-123", controller.signal);

    expect(getSpy).toHaveBeenCalledWith(
      "TransportOffers",
      expect.objectContaining({
        headers: { Authorization: "Bearer jwt-123" },
        signal: controller.signal,
      })
    );
    expect(result.ok).toBe(false);
    expect(result.aborted).toBe(true);
    expect(result.messages).toEqual([]);
    getSpy.mockRestore();
  });

  it("notifies connectivity handler only on network errors, ignores cancellations, and clears on HTTP responses including 5xx", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;
    const connectivityHandler = vi.fn();
    BaseService.setConnectivityHandler(connectivityHandler);

    try {
      // 1. Network failure (no response) -> unreachable = true
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Network Error", "ERR_NETWORK", config);
      };
      const networkResult = await BaseService.getAll("TransportOffers");
      expect(networkResult.ok).toBe(false);
      expect(networkResult.statusCode).toBe(0);
      expect(connectivityHandler).toHaveBeenLastCalledWith(true);

      // 2. Canceled request -> should not invoke handler
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async () => {
        throw new Axios.CanceledError("canceled");
      };
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).not.toHaveBeenCalled();

      // 3. 500 Internal Server Error -> server is reachable -> unreachable = false
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Internal Server Error", "ERR_BAD_RESPONSE", config, undefined, {
          status: 500,
          statusText: "Internal Server Error",
          headers: new AxiosHeaders(),
          config,
          data: { title: "An unexpected error occurred." },
        });
      };
      const serverErrorResult = await BaseService.getAll("TransportOffers");
      expect(serverErrorResult.ok).toBe(false);
      expect(serverErrorResult.statusCode).toBe(500);
      expect(connectivityHandler).toHaveBeenLastCalledWith(false);

      // 4. 503 Service Unavailable -> server is reachable -> unreachable = false
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Service Unavailable", "ERR_BAD_RESPONSE", config, undefined, {
          status: 503,
          statusText: "Service Unavailable",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      };
      const unavailableResult = await BaseService.getAll("TransportOffers");
      expect(unavailableResult.ok).toBe(false);
      expect(unavailableResult.statusCode).toBe(503);
      expect(connectivityHandler).toHaveBeenLastCalledWith(false);

      // 5. 404 Not Found -> server is reachable -> unreachable = false
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Not Found", "ERR_BAD_REQUEST", config, undefined, {
          status: 404,
          statusText: "Not Found",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      };
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).toHaveBeenLastCalledWith(false);

      // 6. 401 Unauthorized with Authorization header -> server reachable (false) AND triggers unauthorized handler
      const unauthorizedHandler = vi.fn();
      BaseService.setUnauthorizedHandler(unauthorizedHandler);
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
          status: 401,
          statusText: "Unauthorized",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      };
      await BaseService.getAll("TransportOffers", "expired-jwt");
      expect(connectivityHandler).toHaveBeenLastCalledWith(false);
      expect(unauthorizedHandler).toHaveBeenCalledTimes(1);

      // 7. 200 OK -> server is reachable -> unreachable = false
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async (config) => ({
        data: [],
        status: 200,
        statusText: "OK",
        headers: new AxiosHeaders(),
        config,
      });
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).toHaveBeenLastCalledWith(false);
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("executes get, getPaged, getResource, put, putResource, delete, and deleteResource through shared executor", async () => {
    const axiosInstance = (
      BaseService as unknown as {
        axios: {
          get: (...args: unknown[]) => Promise<unknown>;
          put: (...args: unknown[]) => Promise<unknown>;
          delete: (...args: unknown[]) => Promise<unknown>;
        };
      }
    ).axios;

    const getSpy = vi
      .spyOn(axiosInstance, "get")
      .mockResolvedValueOnce({ status: 200, statusText: "OK", data: { id: "1" } })
      .mockResolvedValueOnce({
        status: 200,
        statusText: "OK",
        data: { items: [{ id: "1" }], page: 1, pageSize: 10, totalCount: 1, totalPages: 1 },
      })
      .mockResolvedValueOnce({ status: 200, statusText: "OK", data: { email: "a@b.ee" } });

    const putSpy = vi
      .spyOn(axiosInstance, "put")
      .mockResolvedValueOnce({ status: 200, statusText: "OK", data: { id: "1", updated: true } })
      .mockResolvedValueOnce({ status: 200, statusText: "OK", data: { email: "b@b.ee" } });

    const deleteSpy = vi
      .spyOn(axiosInstance, "delete")
      .mockResolvedValueOnce({ status: 204, statusText: "No Content", data: undefined })
      .mockResolvedValueOnce({ status: 204, statusText: "No Content", data: undefined })
      .mockResolvedValueOnce({ status: 204, statusText: "No Content", data: undefined })
      .mockResolvedValueOnce({ status: 204, statusText: "No Content", data: undefined });

    const getRes = await BaseService.get<{ id: string }>("TransportOffers", "1", "jwt-1");
    const pagedRes = await BaseService.getPaged<{ id: string }>("TransportOffers?page=1", "jwt-1");
    const resourceRes = await BaseService.getResource<{ email: string }>(
      "Account/Profile",
      "jwt-1"
    );
    const putRes = await BaseService.put<{ id: string }>(
      "TransportOffers",
      "1",
      { price: 10 },
      "jwt-1"
    );
    const putResourceRes = await BaseService.putResource<{ email: string }>(
      "Account/Profile",
      { email: "b@b.ee" },
      "jwt-1"
    );
    const delRes = await BaseService.delete("TransportOffers", "1", "jwt-1");
    const delWithBodyRes = await BaseService.delete("TransportOffers", "2", "jwt-1", undefined, {
      reason: "Car broke down",
    });
    const delResourceRes = await BaseService.deleteResource("Account/Profile", "jwt-1");
    const delResourceWithBodyRes = await BaseService.deleteResource(
      "TransportOffers/schedule/sched-1",
      "jwt-1",
      undefined,
      { reason: "Schedule cancelled" }
    );

    expect(getRes).toEqual({ ok: true, statusCode: 200, data: { id: "1" } });
    expect(pagedRes.ok).toBe(true);
    expect(pagedRes.data?.items).toHaveLength(1);
    expect(resourceRes).toEqual({ ok: true, statusCode: 200, data: { email: "a@b.ee" } });
    expect(putRes.ok).toBe(true);
    expect(putResourceRes).toEqual({ ok: true, statusCode: 200, data: { email: "b@b.ee" } });
    expect(delRes.ok).toBe(true);
    expect(delWithBodyRes.ok).toBe(true);
    expect(delResourceRes.ok).toBe(true);
    expect(delResourceWithBodyRes.ok).toBe(true);

    expect(getSpy).toHaveBeenNthCalledWith(
      1,
      "TransportOffers/1",
      expect.objectContaining({ headers: { Authorization: "Bearer jwt-1" } })
    );
    expect(putSpy).toHaveBeenNthCalledWith(
      1,
      "TransportOffers/1",
      { price: 10 },
      expect.objectContaining({ headers: { Authorization: "Bearer jwt-1" } })
    );
    expect(deleteSpy).toHaveBeenNthCalledWith(
      1,
      "TransportOffers/1",
      expect.objectContaining({ headers: { Authorization: "Bearer jwt-1" } })
    );
    expect(deleteSpy).toHaveBeenNthCalledWith(
      2,
      "TransportOffers/2",
      expect.objectContaining({
        headers: { Authorization: "Bearer jwt-1" },
        data: { reason: "Car broke down" },
      })
    );
    expect(deleteSpy).toHaveBeenNthCalledWith(
      4,
      "TransportOffers/schedule/sched-1",
      expect.objectContaining({
        headers: { Authorization: "Bearer jwt-1" },
        data: { reason: "Schedule cancelled" },
      })
    );

    getSpy.mockRestore();
    putSpy.mockRestore();
    deleteSpy.mockRestore();
  });

  it("returns method-specific fallback messages on non-2xx resolved responses", async () => {
    const axiosInstance = (
      BaseService as unknown as {
        axios: {
          put: (...args: unknown[]) => Promise<unknown>;
          delete: (...args: unknown[]) => Promise<unknown>;
        };
      }
    ).axios;

    await setAppLanguage("en");
    const putSpy = vi
      .spyOn(axiosInstance, "put")
      .mockResolvedValueOnce({ status: 400, statusText: "", data: null });
    const deleteSpy = vi
      .spyOn(axiosInstance, "delete")
      .mockResolvedValueOnce({ status: 400, statusText: "", data: null });

    const putRes = await BaseService.put("TransportOffers", "1", {}, "jwt-1");
    const delRes = await BaseService.delete("TransportOffers", "1", "jwt-1");

    expect(putRes.ok).toBe(false);
    expect(putRes.messages).toEqual(["Update failed."]);
    expect(delRes.ok).toBe(false);
    expect(delRes.messages).toEqual(["Delete failed."]);

    putSpy.mockRestore();
    deleteSpy.mockRestore();
  });

  it("silently refreshes expired token on 401 using single-flight queue and replays concurrent requests", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    let releaseRefresh!: (token: string | null) => void;
    const refreshHandler = vi.fn(
      () =>
        new Promise<string | null>((resolve) => {
          releaseRefresh = resolve;
        })
    );
    const unauthorizedHandler = vi.fn();
    BaseService.setTokenRefreshHandler(refreshHandler);
    BaseService.setUnauthorizedHandler(unauthorizedHandler);

    axiosInstance.defaults.adapter = async (config) => {
      const auth =
        typeof config.headers?.get === "function"
          ? config.headers.get("Authorization")
          : (config.headers as Record<string, unknown> | undefined)?.Authorization;

      if (auth === "Bearer expired-jwt") {
        throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
          status: 401,
          statusText: "Unauthorized",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      }

      return {
        data: { ok: true, url: config.url },
        status: 200,
        statusText: "OK",
        headers: new AxiosHeaders(),
        config,
      };
    };

    try {
      const p1 = BaseService.getResource<{ ok: boolean; url: string }>(
        "Account/Profile",
        "expired-jwt"
      );
      const p2 = BaseService.getResource<{ ok: boolean; url: string }>(
        "Account/Sessions",
        "expired-jwt"
      );
      const p3 = BaseService.getAll("TransportOffers", "expired-jwt");

      await vi.waitFor(() => {
        expect(refreshHandler).toHaveBeenCalledTimes(1);
      });

      releaseRefresh("fresh-jwt");

      const [r1, r2, r3] = await Promise.all([p1, p2, p3]);
      expect(r1.ok).toBe(true);
      expect(r2.ok).toBe(true);
      expect(r3.ok).toBe(true);
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("calls unauthorized handler once when silent refresh fails and does not loop on repeated 401", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    const refreshHandler = vi.fn().mockResolvedValueOnce(null).mockResolvedValueOnce("still-bad");
    const unauthorizedHandler = vi.fn();
    BaseService.setTokenRefreshHandler(refreshHandler);
    BaseService.setUnauthorizedHandler(unauthorizedHandler);

    axiosInstance.defaults.adapter = async (config) => {
      throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
        status: 401,
        statusText: "Unauthorized",
        headers: new AxiosHeaders(),
        config,
        data: {},
      });
    };

    try {
      const failedRefreshRes = await BaseService.getResource("Account/Profile", "expired-jwt");
      expect(failedRefreshRes.ok).toBe(false);
      expect(failedRefreshRes.statusCode).toBe(401);
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(unauthorizedHandler).toHaveBeenCalledTimes(1);

      // Even if refresh returns a token that still gets 401, retry happens only once
      const repeated401Res = await BaseService.getResource("Account/Profile", "expired-jwt");
      expect(repeated401Res.ok).toBe(false);
      expect(repeated401Res.statusCode).toBe(401);
      expect(refreshHandler).toHaveBeenCalledTimes(2);
      expect(unauthorizedHandler).toHaveBeenCalledTimes(2);
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("classifies terminal 4xx refresh rejections separately from transient network, 408/429, and 5xx failures", () => {
    expect(isTerminalRefreshFailure(0)).toBe(false);
    expect(isTerminalRefreshFailure(null)).toBe(false);
    expect(isTerminalRefreshFailure(undefined)).toBe(false);
    expect(isTerminalRefreshFailure(408)).toBe(false);
    expect(isTerminalRefreshFailure(429)).toBe(false);
    expect(isTerminalRefreshFailure(500)).toBe(false);
    expect(isTerminalRefreshFailure(502)).toBe(false);
    expect(isTerminalRefreshFailure(503)).toBe(false);

    expect(isTerminalRefreshFailure(400)).toBe(true);
    expect(isTerminalRefreshFailure(401)).toBe(true);
    expect(isTerminalRefreshFailure(403)).toBe(true);
    expect(isTerminalRefreshFailure(404)).toBe(true);
  });

  it("preserves stored auth and skips onUnauthorized when Account/Refresh fails due to network error or 5xx, then recovers", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    saveAuthState(
      {
        token: "expired-jwt",
        refreshToken: "valid-rt",
        firstname: "Mari",
        lastname: "Tamm",
      },
      true
    );

    const unauthorizedHandler = vi.fn(() => {
      clearAuthState();
    });
    const connectivityHandler = vi.fn();

    BaseService.setUnauthorizedHandler(unauthorizedHandler);
    BaseService.setConnectivityHandler(connectivityHandler);
    BaseService.setTokenRefreshHandler(async () => {
      const current = loadAuthState();
      if (!current.refreshToken) {
        return { status: "rejected" };
      }
      const res = await AccountService.refreshToken(current.refreshToken);
      if (res.ok && res.data?.token) {
        saveAuthState(
          {
            token: res.data.token,
            refreshToken: res.data.refreshToken ?? current.refreshToken,
            firstname: res.data.firstName ?? current.firstname,
            lastname: res.data.lastName ?? current.lastname,
          },
          true
        );
        return { status: "refreshed", token: res.data.token };
      }
      return isTerminalRefreshFailure(res.statusCode)
        ? { status: "rejected" }
        : { status: "transient_error" };
    });

    let refreshMode: "network" | "500" | "503" | "429" | "success" = "network";
    axiosInstance.defaults.adapter = async (config) => {
      if (config.url?.includes("Account/Refresh")) {
        if (refreshMode === "network") {
          throw new AxiosError("Network Error", "ERR_NETWORK", config);
        }
        if (refreshMode === "500" || refreshMode === "503" || refreshMode === "429") {
          const code = Number(refreshMode);
          throw new AxiosError(`HTTP ${code}`, "ERR_BAD_RESPONSE", config, undefined, {
            status: code,
            statusText: `Error ${code}`,
            headers: new AxiosHeaders(),
            config,
            data: {},
          });
        }
        return {
          data: {
            token: "fresh-jwt",
            refreshToken: "rotated-rt",
            firstName: "Mari",
            lastName: "Tamm",
          },
          status: 200,
          statusText: "OK",
          headers: new AxiosHeaders(),
          config,
        };
      }

      const auth =
        typeof config.headers?.get === "function"
          ? config.headers.get("Authorization")
          : (config.headers as Record<string, unknown> | undefined)?.Authorization;
      if (auth === "Bearer expired-jwt") {
        throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
          status: 401,
          statusText: "Unauthorized",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      }
      return {
        data: { email: "mari@example.com" },
        status: 200,
        statusText: "OK",
        headers: new AxiosHeaders(),
        config,
      };
    };

    try {
      // 1. Network error (statusCode 0) on Account/Refresh -> session preserved
      refreshMode = "network";
      const [networkRes1, networkRes2] = await Promise.all([
        BaseService.getResource("Account/Profile", "expired-jwt"),
        BaseService.getAll("TransportOffers", "expired-jwt"),
      ]);
      expect(networkRes1.ok).toBe(false);
      expect(networkRes1.statusCode).toBe(401);
      expect(networkRes2.ok).toBe(false);
      expect(networkRes2.statusCode).toBe(401);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(connectivityHandler).toHaveBeenLastCalledWith(true);
      expect(loadAuthState().refreshToken).toBe("valid-rt");

      // 2. 500 Internal Server Error on Account/Refresh -> session preserved
      refreshMode = "500";
      const err500Res = await BaseService.getResource("Account/Profile", "expired-jwt");
      expect(err500Res.ok).toBe(false);
      expect(err500Res.statusCode).toBe(401);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState().refreshToken).toBe("valid-rt");

      // 3. 503 Service Unavailable on Account/Refresh -> session preserved
      refreshMode = "503";
      const err503Res = await BaseService.getResource("Account/Profile", "expired-jwt");
      expect(err503Res.ok).toBe(false);
      expect(err503Res.statusCode).toBe(401);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState().refreshToken).toBe("valid-rt");

      // 4. 429 Too Many Requests on Account/Refresh -> session preserved
      refreshMode = "429";
      const err429Res = await BaseService.getResource("Account/Profile", "expired-jwt");
      expect(err429Res.ok).toBe(false);
      expect(err429Res.statusCode).toBe(401);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState().refreshToken).toBe("valid-rt");

      // 5. Recovery: subsequent request refreshes with preserved refreshToken and succeeds
      refreshMode = "success";
      const recoveredRes = await BaseService.getResource<{ email: string }>(
        "Account/Profile",
        "expired-jwt"
      );
      expect(recoveredRes.ok).toBe(true);
      expect(recoveredRes.data).toEqual({ email: "mari@example.com" });
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState().token).toBe("fresh-jwt");
      expect(loadAuthState().refreshToken).toBe("rotated-rt");
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it.each([400, 401, 403])(
    "calls onUnauthorized and clears stored auth when Account/Refresh returns terminal %i",
    async (terminalStatus) => {
      const axiosInstance = (
        BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
      ).axios;
      const originalAdapter = axiosInstance.defaults.adapter;

      saveAuthState(
        {
          token: "expired-jwt",
          refreshToken: "revoked-rt",
          firstname: "Mari",
          lastname: "Tamm",
        },
        true
      );

      const unauthorizedHandler = vi.fn(() => {
        clearAuthState();
      });
      BaseService.setUnauthorizedHandler(unauthorizedHandler);
      BaseService.setTokenRefreshHandler(async () => {
        const current = loadAuthState();
        if (!current.refreshToken) {
          return { status: "rejected" };
        }
        const res = await AccountService.refreshToken(current.refreshToken);
        if (res.ok && res.data?.token) {
          return { status: "refreshed", token: res.data.token };
        }
        return isTerminalRefreshFailure(res.statusCode)
          ? { status: "rejected" }
          : { status: "transient_error" };
      });

      axiosInstance.defaults.adapter = async (config) => {
        if (config.url?.includes("Account/Refresh")) {
          throw new AxiosError(`HTTP ${terminalStatus}`, "ERR_BAD_REQUEST", config, undefined, {
            status: terminalStatus,
            statusText: "Rejected",
            headers: new AxiosHeaders(),
            config,
            data: {},
          });
        }
        throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
          status: 401,
          statusText: "Unauthorized",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      };

      try {
        const res = await BaseService.getResource("Account/Profile", "expired-jwt");
        expect(res.ok).toBe(false);
        expect(res.statusCode).toBe(401);
        expect(unauthorizedHandler).toHaveBeenCalledTimes(1);
        expect(loadAuthState()).toEqual(EMPTY_AUTH);
      } finally {
        axiosInstance.defaults.adapter = originalAdapter;
      }
    }
  );

  it("does not retry or call onUnauthorized when token refresh handler returns aborted", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    saveAuthState(
      {
        token: "new-user-jwt",
        refreshToken: "new-user-rt",
        firstname: "Jüri",
        lastname: "Kask",
      },
      true
    );

    const unauthorizedHandler = vi.fn(() => {
      clearAuthState();
    });
    const refreshHandler = vi.fn().mockResolvedValue({ status: "aborted" });
    BaseService.setUnauthorizedHandler(unauthorizedHandler);
    BaseService.setTokenRefreshHandler(refreshHandler);

    let requestCount = 0;
    axiosInstance.defaults.adapter = async (config) => {
      requestCount += 1;
      throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
        status: 401,
        statusText: "Unauthorized",
        headers: new AxiosHeaders(),
        config,
        data: {},
      });
    };

    try {
      const res = await BaseService.getResource("Account/Profile", "stale-user-jwt");
      expect(res.ok).toBe(false);
      expect(res.statusCode).toBe(401);
      expect(requestCount).toBe(1);
      expect(refreshHandler).toHaveBeenCalledTimes(1);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState()).toMatchObject({
        token: "new-user-jwt",
        refreshToken: "new-user-rt",
      });
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("does not invoke onUnauthorized or token refresh on 401 responses from Account/Logout", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    saveAuthState(
      {
        token: "user-b-jwt",
        refreshToken: "user-b-rt",
        firstname: "Jüri",
        lastname: "Kask",
      },
      true
    );

    const refreshHandler = vi.fn();
    const unauthorizedHandler = vi.fn(() => {
      clearAuthState();
    });
    BaseService.setTokenRefreshHandler(refreshHandler);
    BaseService.setUnauthorizedHandler(unauthorizedHandler);

    axiosInstance.defaults.adapter = async (config) => {
      throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
        status: 401,
        statusText: "Unauthorized",
        headers: new AxiosHeaders(),
        config,
        data: {},
      });
    };

    try {
      const logoutRes = await AccountService.logout("user-a-rt", "user-a-expired-jwt");
      expect(logoutRes.ok).toBe(false);
      expect(logoutRes.statusCode).toBe(401);
      expect(refreshHandler).not.toHaveBeenCalled();
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState()).toMatchObject({
        token: "user-b-jwt",
        refreshToken: "user-b-rt",
      });
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("does not retry delayed User A 401 with User B token or log out User B after logout/re-login", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    saveAuthState(
      {
        token: "user-a-jwt",
        refreshToken: "user-a-rt",
        firstname: "Mari",
        lastname: "Tamm",
      },
      true
    );

    const refreshSpy = vi.spyOn(AccountService, "refreshToken");
    const unauthorizedHandler = vi.fn((failedToken?: string) => {
      const current = loadAuthState();
      if (failedToken && current.token !== failedToken) {
        return;
      }
      clearAuthState();
    });

    BaseService.setUnauthorizedHandler(unauthorizedHandler);
    BaseService.setTokenRefreshHandler(async (failedToken?: string) => {
      const current = loadAuthState();
      if (failedToken && (!current.token || current.token !== failedToken)) {
        return { status: "aborted" };
      }
      if (!current.refreshToken) {
        return { status: "rejected" };
      }
      const res = await AccountService.refreshToken(current.refreshToken);
      if (res.ok && res.data?.token) {
        return { status: "refreshed", token: res.data.token };
      }
      return isTerminalRefreshFailure(res.statusCode)
        ? { status: "rejected" }
        : { status: "transient_error" };
    });

    let rejectUserARequest!: () => void;
    const seenAuthHeadersForProfile: string[] = [];

    axiosInstance.defaults.adapter = async (config) => {
      const authHeader =
        typeof config.headers?.get === "function"
          ? String(config.headers.get("Authorization") ?? "")
          : String((config.headers as Record<string, unknown> | undefined)?.Authorization ?? "");

      if (config.url?.includes("Account/Profile")) {
        seenAuthHeadersForProfile.push(authHeader);
        return await new Promise((_, reject) => {
          rejectUserARequest = () =>
            reject(
              new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
                status: 401,
                statusText: "Unauthorized",
                headers: new AxiosHeaders(),
                config,
                data: {},
              })
            );
        });
      }

      if (config.url?.includes("Account/Logout")) {
        throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
          status: 401,
          statusText: "Unauthorized",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      }

      return {
        data: {},
        status: 200,
        statusText: "OK",
        headers: new AxiosHeaders(),
        config,
      };
    };

    try {
      // 1. User A starts an authenticated request
      const userARequestPromise = BaseService.getResource("Account/Profile", "user-a-jwt");
      await vi.waitFor(() => {
        expect(seenAuthHeadersForProfile).toEqual(["Bearer user-a-jwt"]);
      });

      // 2. User A logs out (local state cleared + Account/Logout returns 401) and User B logs in
      clearAuthState();
      const logoutRes = await AccountService.logout("user-a-rt", "user-a-jwt");
      expect(logoutRes.statusCode).toBe(401);

      saveAuthState(
        {
          token: "user-b-jwt",
          refreshToken: "user-b-rt",
          firstname: "Jüri",
          lastname: "Kask",
        },
        true
      );

      // 3. User A's delayed 401 finally arrives
      rejectUserARequest();
      const userARes = await userARequestPromise;

      expect(userARes.ok).toBe(false);
      expect(userARes.statusCode).toBe(401);
      expect(seenAuthHeadersForProfile).toEqual(["Bearer user-a-jwt"]);
      expect(refreshSpy).not.toHaveBeenCalled();
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(loadAuthState()).toMatchObject({
        token: "user-b-jwt",
        refreshToken: "user-b-rt",
      });
    } finally {
      refreshSpy.mockRestore();
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });

  it("isolates in-flight single-flight refresh promises by failed bearer token across sessions", async () => {
    const axiosInstance = (
      BaseService as unknown as { axios: { defaults: { adapter?: AxiosAdapter } } }
    ).axios;
    const originalAdapter = axiosInstance.defaults.adapter;

    let releaseUserBRefresh!: (result: { status: "refreshed"; token: string }) => void;
    const refreshHandler = vi.fn((failedToken?: string) => {
      if (failedToken === "user-b-jwt") {
        return new Promise<{ status: "refreshed"; token: string }>((resolve) => {
          releaseUserBRefresh = resolve;
        });
      }
      return Promise.resolve({ status: "aborted" as const });
    });
    const unauthorizedHandler = vi.fn();
    BaseService.setTokenRefreshHandler(refreshHandler);
    BaseService.setUnauthorizedHandler(unauthorizedHandler);

    const seenRequests: Array<{ url: string; auth: string }> = [];
    axiosInstance.defaults.adapter = async (config) => {
      const auth =
        typeof config.headers?.get === "function"
          ? String(config.headers.get("Authorization") ?? "")
          : String((config.headers as Record<string, unknown> | undefined)?.Authorization ?? "");
      seenRequests.push({ url: config.url ?? "", auth });

      if (auth === "Bearer user-b-fresh-jwt") {
        return {
          data: { ok: true },
          status: 200,
          statusText: "OK",
          headers: new AxiosHeaders(),
          config,
        };
      }

      throw new AxiosError("Unauthorized", "ERR_BAD_REQUEST", config, undefined, {
        status: 401,
        statusText: "Unauthorized",
        headers: new AxiosHeaders(),
        config,
        data: {},
      });
    };

    try {
      // User B starts a 401 refresh that stays in flight
      const userBPromise = BaseService.getResource("Account/Sessions", "user-b-jwt");
      await vi.waitFor(() => {
        expect(refreshHandler).toHaveBeenCalledWith("user-b-jwt");
      });

      // Delayed 401 from User A arrives while User B's refresh is still pending
      const userARes = await BaseService.getResource("Account/Profile", "user-a-jwt");
      expect(userARes.ok).toBe(false);
      expect(userARes.statusCode).toBe(401);
      expect(refreshHandler).toHaveBeenCalledWith("user-a-jwt");

      // Release User B's refresh -> User B succeeds, User A was never retried with User B's token
      releaseUserBRefresh({ status: "refreshed", token: "user-b-fresh-jwt" });
      const userBRes = await userBPromise;
      expect(userBRes.ok).toBe(true);
      expect(unauthorizedHandler).not.toHaveBeenCalled();
      expect(seenRequests).toEqual([
        { url: "Account/Sessions", auth: "Bearer user-b-jwt" },
        { url: "Account/Profile", auth: "Bearer user-a-jwt" },
        { url: "Account/Sessions", auth: "Bearer user-b-fresh-jwt" },
      ]);
    } finally {
      axiosInstance.defaults.adapter = originalAdapter;
    }
  });
});
