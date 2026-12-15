import { resolveApiBaseUrl, resolveAssetUrl, resolveRealtimeHubUrl } from "./configuration";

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

describe("resolveRealtimeHubUrl", () => {
  it("resolves /hubs/rides at the API root for absolute and relative API base URLs", () => {
    expect(resolveRealtimeHubUrl("https://localhost:44377/api/")).toBe(
      "https://localhost:44377/hubs/rides"
    );
    expect(resolveRealtimeHubUrl("https://api.rideshare.ee/api")).toBe(
      "https://api.rideshare.ee/hubs/rides"
    );
    expect(resolveRealtimeHubUrl("/api/")).toBe("/hubs/rides");
    expect(resolveRealtimeHubUrl("https://rideshare.ee/sub/api/")).toBe(
      "https://rideshare.ee/sub/hubs/rides"
    );
  });
});

describe("resolveAssetUrl", () => {
  it("resolves relative paths against API origin, preserves http(s) URLs, and rejects unsafe schemes", () => {
    expect(resolveAssetUrl(null, "https://localhost:44377/api/")).toBeUndefined();
    expect(resolveAssetUrl("", "https://localhost:44377/api/")).toBeUndefined();
    expect(resolveAssetUrl("javascript:alert(1)", "https://localhost:44377/api/")).toBeUndefined();
    expect(
      resolveAssetUrl("//evil.example/avatar.png", "https://localhost:44377/api/")
    ).toBeUndefined();
    expect(resolveAssetUrl("/api/uploads/avatars/abc.jpg", "https://localhost:44377/api/")).toBe(
      "https://localhost:44377/api/uploads/avatars/abc.jpg"
    );
    expect(resolveAssetUrl("/api/uploads/avatars/abc.jpg", "/api/")).toBe(
      "/api/uploads/avatars/abc.jpg"
    );
    expect(resolveAssetUrl("https://cdn.rideshare.ee/avatars/abc.webp", "/api/")).toBe(
      "https://cdn.rideshare.ee/avatars/abc.webp"
    );
  });
});
