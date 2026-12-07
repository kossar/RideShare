import type { CreateSavedAlertRequest, SavedAlertModel } from "../api/types";
import { CAlerts } from "../configuration";
import type { IFetchResponse } from "../types/IFetchResponse";
import { BaseService, type IPagedResult } from "./BaseService";

export abstract class AlertService {
  static async getAll(
    jwt: string,
    page = 1,
    pageSize = 50,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<SavedAlertModel>>> {
    return BaseService.getPaged<SavedAlertModel>(
      `${CAlerts}?page=${page}&pageSize=${pageSize}`,
      jwt,
      signal
    );
  }

  static async create(
    payload: CreateSavedAlertRequest,
    jwt: string
  ): Promise<IFetchResponse<SavedAlertModel>> {
    return BaseService.post<SavedAlertModel>(payload, CAlerts, jwt);
  }

  static async remove(id: string, jwt: string): Promise<IFetchResponse<unknown>> {
    return BaseService.delete(CAlerts, id, jwt);
  }
}
