import { resolveApiBaseUrl } from "./configuration";

describe("resolveApiBaseUrl", () => {
  it("falls back to default localhost API URL when undefined or blank", () => {
    expect(resolveApiBaseUrl(undefined)).toBe("https://localhost:44377/api/");
    expect(resolveApiBaseUrl("")).toBe("https://localhost:44377/api/");
    expect(resolveApiBaseUrl("   ")).toBe("https://localhost:44377/api/");
  });

  it("preserves trailing slash when provided", () => {
    expect(resolveApiBaseUrl("https://api.rideshare.ee/api/")).toBe(
      "https://api.rideshare.ee/api/"
    );
  });

  it("appends trailing slash when omitted", () => {
    expect(resolveApiBaseUrl("https://api.rideshare.ee/api")).toBe("https://api.rideshare.ee/api/");
  });
});
