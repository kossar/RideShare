import { BaseService } from "./BaseService";

describe("BaseService error handling", () => {
  it("returns structured error response without crashing on network failure", async () => {
    const postSpy = jest
      .spyOn((BaseService as unknown as { axios: { post: jest.Mock } }).axios, "post")
      .mockRejectedValueOnce(new Error("Network Error"));

    const result = await BaseService.post({ email: "a@b.ee" }, "Account/Login");

    expect(result.ok).toBe(false);
    expect(result.statusCode).toBe(0);
    expect(result.messages).toEqual([
      "Server is unreachable. Please check your connection and try again.",
    ]);
    postSpy.mockRestore();
  });

  it("extracts ProblemDetails title when API returns RFC 7807 error", async () => {
    const getSpy = jest
      .spyOn((BaseService as unknown as { axios: { get: jest.Mock } }).axios, "get")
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
});
