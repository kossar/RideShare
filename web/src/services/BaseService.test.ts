import { afterEach, vi } from "vitest";
import { setAppLanguage } from "../i18n";
import { BaseService } from "./BaseService";

describe("BaseService error handling", () => {
  afterEach(async () => {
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
});
