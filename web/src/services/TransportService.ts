import type {
  CancelTransportRequest,
  ChatMessageModel,
  MarkChatMessagesReadResponse,
  OfferForNeedRequest,
  RequestForOfferRequest,
  ScheduleItemModel,
  SendChatMessageRequest,
  TransportMatchModel,
} from "../api/types";
import { CTransports } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService, type IPagedResult } from "./BaseService";

export abstract class TransportService {
  static async getForNeed(
    needId: string,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel[]>> {
    return BaseService.getResource<TransportMatchModel[]>(`${CTransports}/for-need/${needId}`, jwt);
  }

  static async getForOffer(
    offerId: string,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel[]>> {
    return BaseService.getResource<TransportMatchModel[]>(
      `${CTransports}/for-offer/${offerId}`,
      jwt
    );
  }

  static async offerForNeed(
    needId: string,
    payload: OfferForNeedRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>(
      payload,
      `${CTransports}/offer-for-need/${needId}`,
      jwt
    );
  }

  static async requestForOffer(
    offerId: string,
    payload: RequestForOfferRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>(
      payload,
      `${CTransports}/request-for-offer/${offerId}`,
      jwt
    );
  }

  static async accept(id: string, jwt: string): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>({}, `${CTransports}/${id}/accept`, jwt);
  }

  static async decline(id: string, jwt: string): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>({}, `${CTransports}/${id}/decline`, jwt);
  }

  static async cancel(
    id: string,
    jwt: string,
    reason?: string | null
  ): Promise<IFetchResponse<TransportMatchModel>> {
    const payload: CancelTransportRequest = reason?.trim() ? { reason: reason.trim() } : {};
    return BaseService.post<TransportMatchModel>(payload, `${CTransports}/${id}/cancel`, jwt);
  }

  static async getSchedule(
    jwt: string,
    limit = 50,
    includePast = false,
    signal?: AbortSignal
  ): Promise<IFetchResponse<ScheduleItemModel[]>> {
    const query = includePast ? `limit=${limit}&includePast=true` : `limit=${limit}`;
    return BaseService.getResource<ScheduleItemModel[]>(
      `${CTransports}/schedule?${query}`,
      jwt,
      signal
    );
  }

  static async getSchedulePaged(
    jwt: string,
    page = 1,
    pageSize = 50,
    includePast = true,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<ScheduleItemModel>>> {
    const query = `page=${page}&pageSize=${pageSize}&includePast=${includePast ? "true" : "false"}`;
    return BaseService.getPaged<ScheduleItemModel>(
      `${CTransports}/schedule/paged?${query}`,
      jwt,
      signal
    );
  }

  static async getMessages(
    transportId: string,
    jwt: string,
    limit = 100
  ): Promise<IFetchResponse<ChatMessageModel[]>> {
    return BaseService.getResource<ChatMessageModel[]>(
      `${CTransports}/${transportId}/messages?limit=${limit}`,
      jwt
    );
  }

  static async markMessagesRead(
    transportId: string,
    jwt: string
  ): Promise<IFetchResponse<MarkChatMessagesReadResponse>> {
    return BaseService.post<MarkChatMessagesReadResponse>(
      {},
      `${CTransports}/${transportId}/messages/read`,
      jwt
    );
  }

  static async sendMessage(
    transportId: string,
    payload: SendChatMessageRequest,
    jwt: string
  ): Promise<IFetchResponse<ChatMessageModel>> {
    return BaseService.post<ChatMessageModel>(
      payload,
      `${CTransports}/${transportId}/messages`,
      jwt
    );
  }
}
