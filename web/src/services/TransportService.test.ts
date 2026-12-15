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

  it("forwards timeframe, role, status, needsReview, and needsAction filters and fetches needs-action count", async () => {
    const getPagedSpy = vi.spyOn(BaseService, "getPaged").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { items: [], page: 1, pageSize: 50, totalCount: 0, totalPages: 0 },
    });
    const getResourceSpy = vi.spyOn(BaseService, "getResource").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { count: 3 },
    });

    await TransportService.getSchedule("jwt-1", 1, 20, false, undefined, {
      timeframe: "all",
      role: "Driver",
      status: "CancelledOrDenied",
    });
    await TransportService.getSchedulePaged("jwt-2", 2, 25, true, undefined, {
      timeframe: "past",
      role: "Passenger",
      needsReview: true,
      needsAction: true,
    });
    await TransportService.getScheduleNeedsActionCount("jwt-3");
    await TransportService.getScheduleNeedsActionCount("jwt-3", "Driver");

    expect(getPagedSpy).toHaveBeenNthCalledWith(
      1,
      `${CTransports}/schedule?page=1&pageSize=20&includePast=false&timeframe=all&role=Driver&status=CancelledOrDenied`,
      "jwt-1",
      undefined
    );
    expect(getPagedSpy).toHaveBeenNthCalledWith(
      2,
      `${CTransports}/schedule/paged?page=2&pageSize=25&includePast=true&timeframe=past&role=Passenger&needsReview=true&needsAction=true`,
      "jwt-2",
      undefined
    );
    expect(getResourceSpy).toHaveBeenNthCalledWith(
      1,
      `${CTransports}/schedule/needs-action-count`,
      "jwt-3",
      undefined
    );
    expect(getResourceSpy).toHaveBeenNthCalledWith(
      2,
      `${CTransports}/schedule/needs-action-count?role=Driver`,
      "jwt-3",
      undefined
    );
  });

  it("posts ride-day check-in updates via BaseService.post", async () => {
    const postSpy = vi.spyOn(BaseService, "post").mockResolvedValue({
      ok: true,
      statusCode: 200,
      data: { id: "tr-1", status: "Accepted" },
    });

    const res = await TransportService.checkIn(
      "tr-1",
      { status: "RunningLate", delayMinutes: 15 },
      "jwt-checkin"
    );

    expect(res.ok).toBe(true);
    expect(postSpy).toHaveBeenCalledWith(
      { status: "RunningLate", delayMinutes: 15 },
      `${CTransports}/tr-1/check-in`,
      "jwt-checkin"
    );
  });
});
