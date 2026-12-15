import { vi } from "vitest";
import {
  CAccountAvatar,
  CAccountBlocks,
  CAccountExportData,
  CAccountSessions,
  CConfirmEmail,
  CLogout,
  CProfile,
  CRefresh,
  CRegister,
  CResendConfirmationEmail,
} from "../configuration";
import { AccountService } from "./AccountService";
import { BaseService } from "./BaseService";

describe("AccountService.validatePassword", () => {
  it("flags undefined, empty, or too-short passwords as errors", () => {
    expect(AccountService.validatePassword(undefined)).toBe(true);
    expect(AccountService.validatePassword("")).toBe(true);
    expect(AccountService.validatePassword("Test123")).toBe(true); // 7 chars
  });

  it("flags passwords missing uppercase, lowercase, or digit as errors", () => {
    expect(AccountService.validatePassword("test1234")).toBe(true); // no upper
    expect(AccountService.validatePassword("TEST1234")).toBe(true); // no lower
    expect(AccountService.validatePassword("TestTest")).toBe(true); // no digit
  });

  it("accepts valid 8+ char passwords with upper, lower, and digit", () => {
    expect(AccountService.validatePassword("Test1234")).toBe(false);
    expect(AccountService.validatePassword("Str0ng!Pass")).toBe(false);
  });
});

describe("AccountService.validateRegister", () => {
  const validPayload = {
    email: "user@rideshare.ee",
    firstName: "Mari",
    lastName: "Tamm",
    phoneNumber: "55512345",
    password: "Password1",
    passwordConfirmation: "Password1",
  };

  it("passes for a valid registration payload", () => {
    const result = AccountService.validateRegister(validPayload);
    expect(result.anyError).toBe(false);
  });

  it("flags invalid email and mismatched password confirmation", () => {
    const result = AccountService.validateRegister({
      ...validPayload,
      email: "not-an-email",
      passwordConfirmation: "Different1",
    });
    expect(result.emailError).toBe(true);
    expect(result.passwordConfirmationError).toBe(true);
    expect(result.anyError).toBe(true);
  });
});

describe("AccountService API methods", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("forwards phoneNumber when registering", async () => {
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { token: "jwt-1", firstName: "Mari", lastName: "Tamm" },
    });

    const res = await AccountService.register({
      email: "mari@rideshare.ee",
      firstName: "Mari",
      lastName: "Tamm",
      phoneNumber: " +372 5551 2345 ",
      password: "Password1",
      passwordConfirmation: "Password1",
    });

    expect(postSpy).toHaveBeenCalledWith(
      expect.objectContaining({ phoneNumber: "+372 5551 2345" }),
      CRegister
    );
    expect(res).toEqual({ token: "jwt-1", firstname: "Mari", lastname: "Tamm" });
  });

  it("calls profile GET, PUT, and DELETE endpoints via BaseService", async () => {
    const getSpy = vi.spyOn(BaseService, "getResource").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        firstName: "Mari",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      },
    });
    const putSpy = vi.spyOn(BaseService, "putResource").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        firstName: "Mari-Liis",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      },
    });
    const deleteSpy = vi.spyOn(BaseService, "deleteResource").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    await AccountService.getProfile("jwt-token");
    await AccountService.updateProfile(
      {
        firstName: "Mari-Liis",
        lastName: "Tamm",
        email: "mari@rideshare.ee",
        phoneNumber: "+372 5551 2345",
      },
      "jwt-token"
    );
    await AccountService.deleteProfile("jwt-token");

    expect(getSpy).toHaveBeenCalledWith(CProfile, "jwt-token", undefined);
    expect(putSpy).toHaveBeenCalledWith(
      CProfile,
      expect.objectContaining({ firstName: "Mari-Liis" }),
      "jwt-token"
    );
    expect(deleteSpy).toHaveBeenCalledWith(CProfile, "jwt-token");
  });

  it("calls confirmEmail and resendConfirmationEmail endpoints via BaseService", async () => {
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { messages: ["OK"] },
    });

    await AccountService.confirmEmail({ email: "mari@rideshare.ee", token: "tok-1" });
    await AccountService.resendConfirmationEmail("jwt-token");

    expect(postSpy).toHaveBeenNthCalledWith(
      1,
      { email: "mari@rideshare.ee", token: "tok-1" },
      CConfirmEmail,
      undefined,
      undefined
    );
    expect(postSpy).toHaveBeenNthCalledWith(
      2,
      {},
      CResendConfirmationEmail,
      "jwt-token",
      undefined
    );
  });

  it("calls getBlocks, blockUser, and unblockUser endpoints via BaseService", async () => {
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 20, totalCount: 0, totalPages: 0 },
    });
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 201,
      data: {
        id: "blk-1",
        blockedUserId: "usr-2",
        firstName: "Bob",
        lastName: "Kivi",
        createdAt: "2026-12-08T00:00:00Z",
        hasUpcomingAcceptedRide: false,
      },
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    await AccountService.getBlocks("jwt-token", 2, 10);
    await AccountService.blockUser("usr-2", "jwt-token");
    await AccountService.unblockUser("usr-2", "jwt-token");

    expect(getPagedSpy).toHaveBeenCalledWith(
      `${CAccountBlocks}?page=2&pageSize=10`,
      "jwt-token",
      undefined
    );
    expect(postSpy).toHaveBeenCalledWith({ blockedUserId: "usr-2" }, CAccountBlocks, "jwt-token");
    expect(deleteSpy).toHaveBeenCalledWith(CAccountBlocks, "usr-2", "jwt-token");
  });

  it("calls exportData endpoint via BaseService", async () => {
    const getSpy = vi.spyOn(BaseService, "getResource").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        exportedAt: "2026-12-08T00:00:00Z",
        profile: { email: "mari@rideshare.ee" },
        vehicles: [],
        locations: [],
        ads: { offers: [], needs: [] },
        bookings: [],
        reviews: [],
        notifications: [],
      },
    });

    const result = await AccountService.exportData("jwt-token");

    expect(getSpy).toHaveBeenCalledWith(CAccountExportData, "jwt-token", undefined);
    expect(result.ok).toBe(true);
    expect(result.data?.profile?.email).toBe("mari@rideshare.ee");
  });

  it("calls refreshToken, logout, getSessions, revokeSession, and revokeOtherSessions via BaseService", async () => {
    const postSpy = vi
      .spyOn(BaseService, "post")
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 200,
        data: { token: "jwt-2", refreshToken: "rt-2", firstName: "Mari", lastName: "Tamm" },
      })
      .mockResolvedValueOnce({
        ok: true,
        statusCode: 204,
      });
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: {
        items: [
          {
            id: "sess-1",
            deviceName: "Chrome on Windows",
            createdAt: "2026-12-08T00:00:00Z",
            expiresAt: "2027-03-08T00:00:00Z",
            isCurrent: true,
          },
        ],
        page: 1,
        pageSize: 20,
        totalCount: 1,
        totalPages: 1,
      },
    });
    const deleteSpy = vi.spyOn(BaseService, "delete").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });
    const deleteResourceSpy = vi.spyOn(BaseService, "deleteResource").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const refreshRes = await AccountService.refreshToken("rt-1");
    await AccountService.logout("rt-2", "jwt-2");
    const sessionsRes = await AccountService.getSessions("jwt-2", 1, 20);
    await AccountService.revokeSession("sess-1", "jwt-2");
    await AccountService.revokeOtherSessions("jwt-2");

    expect(refreshRes.data?.refreshToken).toBe("rt-2");
    expect(sessionsRes.data?.items).toHaveLength(1);
    expect(postSpy).toHaveBeenNthCalledWith(
      1,
      { refreshToken: "rt-1" },
      CRefresh,
      undefined,
      undefined
    );
    expect(postSpy).toHaveBeenNthCalledWith(2, { refreshToken: "rt-2" }, CLogout, "jwt-2");
    expect(getPagedSpy).toHaveBeenCalledWith(
      `${CAccountSessions}?page=1&pageSize=20`,
      "jwt-2",
      undefined
    );
    expect(deleteSpy).toHaveBeenCalledWith(CAccountSessions, "sess-1", "jwt-2");
    expect(deleteResourceSpy).toHaveBeenCalledWith(CAccountSessions, "jwt-2");
  });

  it("uploads and deletes profile avatar via BaseService", async () => {
    const postFormSpy = vi.spyOn(BaseService, "postForm").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { avatarUrl: "/api/uploads/avatars/test.jpg" },
    });
    const deleteResourceSpy = vi.spyOn(BaseService, "deleteResource").mockResolvedValue({
      ok: true,
      statusCode: 204,
    });

    const file = new File([new Uint8Array([0xff, 0xd8, 0xff])], "photo.jpg", {
      type: "image/jpeg",
    });
    const uploadRes = await AccountService.uploadAvatar(file, "jwt-token");
    await AccountService.deleteAvatar("jwt-token");

    expect(uploadRes.ok).toBe(true);
    expect(uploadRes.data?.avatarUrl).toBe("/api/uploads/avatars/test.jpg");
    expect(postFormSpy).toHaveBeenCalledWith(
      CAccountAvatar,
      expect.any(FormData),
      "jwt-token",
      undefined
    );
    const sentForm = postFormSpy.mock.calls[0][1];
    expect(sentForm.get("file")).toBe(file);
    expect(deleteResourceSpy).toHaveBeenCalledWith(CAccountAvatar, "jwt-token");
  });
});
