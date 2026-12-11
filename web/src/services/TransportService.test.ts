import { afterEach, describe, expect, it, vi } from "vitest";
import { CAdmin, CTransports } from "../configuration";
import { BaseService } from "./BaseService";
import { ModerationService } from "./ModerationService";
import { TransportService } from "./TransportService";

describe("TransportService & ModerationService contract calls", () => {
  afterEach(() => {
    vi.restoreAllMocks();
  });

  it("calls TransportService.getById via BaseService.getResource", async () => {
    const getResourceSpy = vi.spyOn(BaseService, "getResource").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { id: "tr-1", status: "Accepted" },
    });

    const res = await TransportService.getById("tr-1", "jwt-token");

    expect(res.ok).toBe(true);
    expect(getResourceSpy).toHaveBeenCalledWith(`${CTransports}/tr-1`, "jwt-token");
  });

  it("forwards pagination and optional status query params in getForNeed and getForOffer", async () => {
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });

    await TransportService.getForNeed("need-1", "jwt-1");
    await TransportService.getForNeed("need-1", "jwt-1", 2, 10, "Accepted");
    await TransportService.getForOffer("offer-1", "jwt-2");
    await TransportService.getForOffer("offer-1", "jwt-2", 3, 25, "Submitted");

    expect(getPagedSpy).toHaveBeenNthCalledWith(
      1,
      `${CTransports}/for-need/need-1?page=1&pageSize=50`,
      "jwt-1"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      2,
      `${CTransports}/for-need/need-1?page=2&pageSize=10&status=Accepted`,
      "jwt-1"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      3,
      `${CTransports}/for-offer/offer-1?page=1&pageSize=50`,
      "jwt-2"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      4,
      `${CTransports}/for-offer/offer-1?page=3&pageSize=25&status=Submitted`,
      "jwt-2"
    );
  });

  it("forwards status, search, and pagination params in ModerationService.getReports and getUsers", async () => {
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });

    await ModerationService.getReports("jwt-admin", "Open", 2, 20);
    await ModerationService.getReports("jwt-admin", "All", 1, 50);
    await ModerationService.getUsers("jwt-admin", " mari ", 2, 15);
    await ModerationService.getUsers("jwt-admin", "   ", 1, 50);

    expect(getPagedSpy).toHaveBeenNthCalledWith(
      1,
      `${CAdmin}/reports?page=2&pageSize=20&status=Open`,
      "jwt-admin"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      2,
      `${CAdmin}/reports?page=1&pageSize=50`,
      "jwt-admin"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      3,
      `${CAdmin}/users?page=2&pageSize=15&search=mari`,
      "jwt-admin"
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      4,
      `${CAdmin}/users?page=1&pageSize=50`,
      "jwt-admin"
    );
  });
});
