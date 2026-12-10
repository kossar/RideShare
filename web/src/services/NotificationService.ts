import type {
  MarkAllReadResponse,
  NotificationModel,
  NotificationPreferencesResponse,
  NotificationsResponse,
  UpdateNotificationPreferencesRequest,
} from "../api/types";
import { CNotifications } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class NotificationService {
  static async getAll(
    jwt: string,
    page = 1,
    pageSize = 30,
    unreadOnly = false
  ): Promise<IFetchResponse<NotificationsResponse>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
      unreadOnly: unreadOnly ? "true" : "false",
    });
    return BaseService.getResource<NotificationsResponse>(
      `${CNotifications}?${params.toString()}`,
      jwt
    );
  }

  static async markAsRead(id: string, jwt: string): Promise<IFetchResponse<NotificationModel>> {
    return BaseService.post<NotificationModel>({}, `${CNotifications}/${id}/read`, jwt);
  }

  static async markAllAsRead(jwt: string): Promise<IFetchResponse<MarkAllReadResponse>> {
    return BaseService.post<MarkAllReadResponse>({}, `${CNotifications}/read-all`, jwt);
  }

  static async getPreferences(
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<NotificationPreferencesResponse>> {
    return BaseService.getResource<NotificationPreferencesResponse>(
      `${CNotifications}/preferences`,
      jwt,
      signal
    );
  }

  static async updatePreferences(
    payload: UpdateNotificationPreferencesRequest,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<NotificationPreferencesResponse>> {
    return BaseService.putResource<NotificationPreferencesResponse>(
      `${CNotifications}/preferences`,
      payload,
      jwt,
      signal
    );
  }
}
