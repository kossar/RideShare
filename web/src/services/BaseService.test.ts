import Axios, { AxiosAdapter, AxiosError, AxiosHeaders } from "axios";
import { afterEach, vi } from "vitest";
import { setAppLanguage } from "../i18n";
import { BaseService, isEmailVerificationRequiredError } from "./BaseService";

describe("BaseService error handling", () => {
  afterEach(async () => {
    BaseService.setConnectivityHandler(undefined);
    BaseService.setTokenRefreshHandler(undefined);
    BaseService.setUnauthorizedHandler(undefined);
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
    const delResourceRes = await BaseService.deleteResource("Account/Profile", "jwt-1");

    expect(getRes).toEqual({ ok: true, statusCode: 200, data: { id: "1" } });
    expect(pagedRes.ok).toBe(true);
    expect(pagedRes.data?.items).toHaveLength(1);
    expect(resourceRes).toEqual({ ok: true, statusCode: 200, data: { email: "a@b.ee" } });
    expect(putRes.ok).toBe(true);
    expect(putResourceRes).toEqual({ ok: true, statusCode: 200, data: { email: "b@b.ee" } });
    expect(delRes.ok).toBe(true);
    expect(delResourceRes.ok).toBe(true);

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
});
