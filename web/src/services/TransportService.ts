import type {
  BroadcastOfferMessageResponse,
  CancelTransportRequest,
  ChatMessageModel,
  ChatMessagesResponse,
  CheckInTransportRequest,
  CloneTransportAdRequest,
  ConversationsResponse,
  DisputeNoShowRequest,
  FrequentRouteModel,
  JoinOfferWaitlistRequest,
  LiveLocationModel,
  MarkChatMessagesReadResponse,
  OfferForNeedRequest,
  OfferWaitlistEntryModel,
  ReportNoShowRequest,
  RequestForOfferRequest,
  ScheduleItemModel,
  ScheduleNeedsActionCountModel,
  SendChatMessageRequest,
  TransportAdListModel,
  TransportMatchModel,
  TransportNeedModel,
  TransportOfferModel,
  TripShareLinkModel,
  UpdateLiveLocationRequest,
  UpdateTransportRequest,
} from "../api/types";
import { CTransportNeeds, CTransportOffers, CTransports } from "../configuration";
import { notifyUnreadMessagesChanged } from "../helpers/chatEvents";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService, type IPagedResult } from "./BaseService";

export interface ScheduleQueryOptions {
  timeframe?: "upcoming" | "past" | "all";
  role?: "Passenger" | "Driver";
  status?:
    | "Open"
    | "Submitted"
    | "Accepted"
    | "Denied"
    | "Completed"
    | "Cancelled"
    | "NoShow"
    | "Expired"
    | "CancelledOrDenied";
  needsReview?: boolean;
  needsAction?: boolean;
}

function buildScheduleParams(
  page: number,
  pageSize: number,
  includePast: boolean,
  options?: ScheduleQueryOptions
): URLSearchParams {
  const params = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
    includePast: includePast ? "true" : "false",
  });
  if (options?.timeframe) {
    params.set("timeframe", options.timeframe);
  }
  if (options?.role) {
    params.set("role", options.role);
  }
  if (options?.status) {
    params.set("status", options.status);
  }
  if (options?.needsReview) {
    params.set("needsReview", "true");
  }
  if (options?.needsAction) {
    params.set("needsAction", "true");
  }
  return params;
}

export abstract class TransportService {
  static async getById(id: string, jwt: string): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.getResource<TransportMatchModel>(`${CTransports}/${id}`, jwt);
  }

  static async getForNeed(
    needId: string,
    jwt: string,
    page = 1,
    pageSize = 50,
    status?: string
  ): Promise<IFetchResponse<IPagedResult<TransportMatchModel>>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (status) {
      params.set("status", status);
    }
    return BaseService.getPaged<TransportMatchModel>(
      `${CTransports}/for-need/${needId}?${params.toString()}`,
      jwt
    );
  }

  static async getForOffer(
    offerId: string,
    jwt: string,
    page = 1,
    pageSize = 50,
    status?: string
  ): Promise<IFetchResponse<IPagedResult<TransportMatchModel>>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (status) {
      params.set("status", status);
    }
    return BaseService.getPaged<TransportMatchModel>(
      `${CTransports}/for-offer/${offerId}?${params.toString()}`,
      jwt
    );
  }

  static async getMyActiveOffers(
    jwt: string,
    page = 1,
    pageSize = 50,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<TransportAdListModel>>> {
    const params = new URLSearchParams({
      status: "active",
      page: String(page),
      pageSize: String(pageSize),
    });
    return BaseService.getPaged<TransportAdListModel>(
      `${CTransportOffers}/mine?${params.toString()}`,
      jwt,
      signal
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

  static async updateRequest(
    id: string,
    payload: UpdateTransportRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.put<TransportMatchModel>(CTransports, id, payload, jwt);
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

  static async complete(id: string, jwt: string): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>({}, `${CTransports}/${id}/complete`, jwt);
  }

  static async reportNoShow(
    id: string,
    jwt: string,
    reason?: string | null
  ): Promise<IFetchResponse<TransportMatchModel>> {
    const payload: ReportNoShowRequest = reason?.trim() ? { reason: reason.trim() } : {};
    return BaseService.post<TransportMatchModel>(payload, `${CTransports}/${id}/no-show`, jwt);
  }

  static async disputeNoShow(
    id: string,
    jwt: string,
    reason: string
  ): Promise<IFetchResponse<TransportMatchModel>> {
    const payload: DisputeNoShowRequest = { reason: reason.trim() };
    return BaseService.post<TransportMatchModel>(
      payload,
      `${CTransports}/${id}/dispute-no-show`,
      jwt
    );
  }

  static async checkIn(
    id: string,
    payload: CheckInTransportRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>(payload, `${CTransports}/${id}/check-in`, jwt);
  }

  static async getSchedule(
    jwt: string,
    page = 1,
    pageSize = 50,
    includePast = false,
    signal?: AbortSignal,
    options?: ScheduleQueryOptions
  ): Promise<IFetchResponse<IPagedResult<ScheduleItemModel>>> {
    const params = buildScheduleParams(page, pageSize, includePast, options);
    return BaseService.getPaged<ScheduleItemModel>(
      `${CTransports}/schedule?${params.toString()}`,
      jwt,
      signal
    );
  }

  static async getSchedulePaged(
    jwt: string,
    page = 1,
    pageSize = 50,
    includePast = true,
    signal?: AbortSignal,
    options?: ScheduleQueryOptions
  ): Promise<IFetchResponse<IPagedResult<ScheduleItemModel>>> {
    const params = buildScheduleParams(page, pageSize, includePast, options);
    return BaseService.getPaged<ScheduleItemModel>(
      `${CTransports}/schedule/paged?${params.toString()}`,
      jwt,
      signal
    );
  }

  static async getScheduleNeedsActionCount(
    jwt: string,
    role?: "Passenger" | "Driver",
    signal?: AbortSignal
  ): Promise<IFetchResponse<ScheduleNeedsActionCountModel>> {
    const params = new URLSearchParams();
    if (role) {
      params.set("role", role);
    }
    const qs = params.toString();
    return BaseService.getResource<ScheduleNeedsActionCountModel>(
      `${CTransports}/schedule/needs-action-count${qs ? `?${qs}` : ""}`,
      jwt,
      signal
    );
  }

  static async getMessages(
    transportId: string,
    jwt: string,
    limit = 100,
    options?: { before?: string; after?: string }
  ): Promise<IFetchResponse<ChatMessagesResponse>> {
    const params = new URLSearchParams({ limit: String(limit) });
    if (options?.before) {
      params.set("before", options.before);
    }
    if (options?.after) {
      params.set("after", options.after);
    }
    return BaseService.getResource<ChatMessagesResponse>(
      `${CTransports}/${transportId}/messages?${params.toString()}`,
      jwt
    );
  }

  static async getConversations(
    jwt: string,
    page = 1,
    pageSize = 20,
    signal?: AbortSignal
  ): Promise<IFetchResponse<ConversationsResponse>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    return BaseService.getResource<ConversationsResponse>(
      `${CTransports}/conversations?${params.toString()}`,
      jwt,
      signal
    );
  }

  static async markMessagesRead(
    transportId: string,
    jwt: string
  ): Promise<IFetchResponse<MarkChatMessagesReadResponse>> {
    const res = await BaseService.post<MarkChatMessagesReadResponse>(
      {},
      `${CTransports}/${transportId}/messages/read`,
      jwt
    );
    if (res.ok && (res.data?.markedCount ?? 0) > 0) {
      notifyUnreadMessagesChanged();
    }
    return res;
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

  static async broadcastToOffer(
    offerId: string,
    payload: SendChatMessageRequest,
    jwt: string
  ): Promise<IFetchResponse<BroadcastOfferMessageResponse>> {
    return BaseService.post<BroadcastOfferMessageResponse>(
      payload,
      `${CTransportOffers}/${offerId}/broadcast`,
      jwt
    );
  }

  static async getSuggestions(
    adType: "Need" | "Offer",
    adId: string,
    jwt: string,
    page = 1,
    pageSize = 10,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<TransportAdListModel>>> {
    const params = new URLSearchParams({
      adType,
      adId,
      page: String(page),
      pageSize: String(pageSize),
    });
    return BaseService.getPaged<TransportAdListModel>(
      `${CTransports}/suggestions?${params.toString()}`,
      jwt,
      signal
    );
  }

  static async downloadCalendarIcs(
    transportId: string,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<string>> {
    return BaseService.getText(`${CTransports}/${transportId}/calendar.ics`, jwt, signal);
  }

  static async createOrGetShareLink(
    transportId: string,
    jwt: string
  ): Promise<IFetchResponse<TripShareLinkModel>> {
    return BaseService.post<TripShareLinkModel>(
      {},
      `${CTransports}/${transportId}/share-link`,
      jwt
    );
  }

  static async revokeShareLink(transportId: string, jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(`${CTransports}/${transportId}/share-link`, jwt);
  }

  static async updateLiveLocation(
    offerId: string,
    payload: UpdateLiveLocationRequest,
    jwt: string
  ): Promise<IFetchResponse<LiveLocationModel>> {
    return BaseService.post<LiveLocationModel>(
      payload,
      `${CTransportOffers}/${offerId}/live-location`,
      jwt
    );
  }

  static async stopLiveLocation(offerId: string, jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(`${CTransportOffers}/${offerId}/live-location`, jwt);
  }

  static async cloneOffer(
    offerId: string,
    payload: CloneTransportAdRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportOfferModel>> {
    return BaseService.post<TransportOfferModel>(
      payload,
      `${CTransportOffers}/${offerId}/clone`,
      jwt
    );
  }

  static async cloneNeed(
    needId: string,
    payload: CloneTransportAdRequest,
    jwt: string
  ): Promise<IFetchResponse<TransportNeedModel>> {
    return BaseService.post<TransportNeedModel>(payload, `${CTransportNeeds}/${needId}/clone`, jwt);
  }

  static async getFrequentRoutes(
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<FrequentRouteModel[]>> {
    return BaseService.getAll<FrequentRouteModel>(`${CTransports}/frequent-routes`, jwt, signal);
  }

  static async joinOfferWaitlist(
    offerId: string,
    jwt: string,
    payload: JoinOfferWaitlistRequest = { requestedSeats: 1 }
  ): Promise<IFetchResponse<OfferWaitlistEntryModel>> {
    return BaseService.post<OfferWaitlistEntryModel>(
      payload,
      `${CTransportOffers}/${offerId}/waitlist`,
      jwt
    );
  }

  static async leaveOfferWaitlist(offerId: string, jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(`${CTransportOffers}/${offerId}/waitlist`, jwt);
  }
}
