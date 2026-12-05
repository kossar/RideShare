import type {
  AdminUserModel,
  CreateReportRequest,
  CreateUpdateFaqRequest,
  FaqItemModel,
  ReportModel,
  ResolveReportRequest,
} from "../api/types";
import { CAdmin, CFaq, CReports } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class ModerationService {
  static async createReport(
    payload: CreateReportRequest,
    jwt: string
  ): Promise<IFetchResponse<ReportModel>> {
    return BaseService.post<ReportModel>(payload, CReports, jwt);
  }

  static async getReports(
    jwt: string,
    status?: string,
    limit = 50
  ): Promise<IFetchResponse<ReportModel[]>> {
    const params = new URLSearchParams({ limit: String(limit) });
    if (status && status !== "All") {
      params.set("status", status);
    }
    return BaseService.getResource<ReportModel[]>(`${CAdmin}/reports?${params.toString()}`, jwt);
  }

  static async resolveReport(
    id: string,
    payload: ResolveReportRequest,
    jwt: string
  ): Promise<IFetchResponse<ReportModel>> {
    return BaseService.post<ReportModel>(payload, `${CAdmin}/reports/${id}/resolve`, jwt);
  }

  static async hideAd(
    adType: "Need" | "Offer",
    adId: string,
    jwt: string
  ): Promise<IFetchResponse<unknown>> {
    return BaseService.delete(`${CAdmin}/ads/${adType.toLowerCase()}`, adId, jwt);
  }

  static async getUsers(
    jwt: string,
    search?: string,
    limit = 50
  ): Promise<IFetchResponse<AdminUserModel[]>> {
    const params = new URLSearchParams({ limit: String(limit) });
    if (search?.trim()) {
      params.set("search", search.trim());
    }
    return BaseService.getResource<AdminUserModel[]>(`${CAdmin}/users?${params.toString()}`, jwt);
  }

  static async lockUser(id: string, jwt: string): Promise<IFetchResponse<AdminUserModel>> {
    return BaseService.post<AdminUserModel>({}, `${CAdmin}/users/${id}/lock`, jwt);
  }

  static async unlockUser(id: string, jwt: string): Promise<IFetchResponse<AdminUserModel>> {
    return BaseService.post<AdminUserModel>({}, `${CAdmin}/users/${id}/unlock`, jwt);
  }

  static async getFaqs(): Promise<IFetchResponse<FaqItemModel[]>> {
    return BaseService.getResource<FaqItemModel[]>(CFaq);
  }

  static async createFaq(
    payload: CreateUpdateFaqRequest,
    jwt: string
  ): Promise<IFetchResponse<FaqItemModel>> {
    return BaseService.post<FaqItemModel>(payload, CFaq, jwt);
  }

  static async updateFaq(
    id: string,
    payload: CreateUpdateFaqRequest,
    jwt: string
  ): Promise<IFetchResponse<FaqItemModel>> {
    return BaseService.put<FaqItemModel>(CFaq, id, payload, jwt);
  }

  static async deleteFaq(id: string, jwt: string): Promise<IFetchResponse<unknown>> {
    return BaseService.delete(CFaq, id, jwt);
  }
}
