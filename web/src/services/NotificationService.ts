import type { MarkAllReadResponse, NotificationModel, NotificationsResponse } from "../api/types";
import { CNotifications } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class NotificationService {
  static async getAll(jwt: string, limit = 30): Promise<IFetchResponse<NotificationsResponse>> {
    return BaseService.getResource<NotificationsResponse>(`${CNotifications}?limit=${limit}`, jwt);
  }

  static async markAsRead(id: string, jwt: string): Promise<IFetchResponse<NotificationModel>> {
    return BaseService.post<NotificationModel>({}, `${CNotifications}/${id}/read`, jwt);
  }

  static async markAllAsRead(jwt: string): Promise<IFetchResponse<MarkAllReadResponse>> {
    return BaseService.post<MarkAllReadResponse>({}, `${CNotifications}/read-all`, jwt);
  }
}
