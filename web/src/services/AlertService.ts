import type {
  CreateSavedAlertRequest,
  SavedAlertModel,
  SetSavedAlertActiveRequest,
  TransportAdListModel,
  UpdateSavedAlertRequest,
} from "../api/types";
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

  static async update(
    id: string,
    payload: UpdateSavedAlertRequest,
    jwt: string
  ): Promise<IFetchResponse<SavedAlertModel>> {
    return BaseService.put<SavedAlertModel>(CAlerts, id, payload, jwt);
  }

  static async setActive(
    id: string,
    isActive: boolean,
    jwt: string
  ): Promise<IFetchResponse<SavedAlertModel>> {
    const payload: SetSavedAlertActiveRequest = { isActive };
    return BaseService.patchResource<SavedAlertModel>(`${CAlerts}/${id}/active`, payload, jwt);
  }

  static async getMatches(
    id: string,
    jwt: string,
    page = 1,
    pageSize = 20,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<TransportAdListModel>>> {
    return BaseService.getPaged<TransportAdListModel>(
      `${CAlerts}/${id}/matches?page=${page}&pageSize=${pageSize}`,
      jwt,
      signal
    );
  }

  static async remove(id: string, jwt: string): Promise<IFetchResponse<unknown>> {
    return BaseService.delete(CAlerts, id, jwt);
  }
}
