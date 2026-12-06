import Axios, { AxiosAdapter, AxiosError, AxiosHeaders } from "axios";
import { afterEach, vi } from "vitest";
import { setAppLanguage } from "../i18n";
import { BaseService } from "./BaseService";

describe("BaseService error handling", () => {
  afterEach(async () => {
    BaseService.setConnectivityHandler(undefined);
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

  it("notifies connectivity handler on network/5xx errors, ignores cancellations, and clears on response", async () => {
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
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).toHaveBeenLastCalledWith(true);

      // 2. Canceled request -> should not invoke handler
      connectivityHandler.mockClear();
      axiosInstance.defaults.adapter = async () => {
        throw new Axios.CanceledError("canceled");
      };
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).not.toHaveBeenCalled();

      // 3. 503 Service Unavailable -> unreachable = true
      axiosInstance.defaults.adapter = async (config) => {
        throw new AxiosError("Service Unavailable", "ERR_BAD_RESPONSE", config, undefined, {
          status: 503,
          statusText: "Service Unavailable",
          headers: new AxiosHeaders(),
          config,
          data: {},
        });
      };
      await BaseService.getAll("TransportOffers");
      expect(connectivityHandler).toHaveBeenLastCalledWith(true);

      // 4. 404 Not Found -> server is reachable -> unreachable = false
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

      // 5. 401 Unauthorized with Authorization header -> server reachable (false) AND triggers unauthorized handler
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

      // 6. 200 OK -> server is reachable -> unreachable = false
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
});
