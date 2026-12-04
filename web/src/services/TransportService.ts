import type {
  OfferForNeedRequest,
  RequestForOfferRequest,
  ScheduleItemModel,
  TransportMatchModel,
} from "../api/types";
import { CTransports } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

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

  static async cancel(id: string, jwt: string): Promise<IFetchResponse<TransportMatchModel>> {
    return BaseService.post<TransportMatchModel>({}, `${CTransports}/${id}/cancel`, jwt);
  }

  static async getSchedule(jwt: string, limit = 50): Promise<IFetchResponse<ScheduleItemModel[]>> {
    return BaseService.getResource<ScheduleItemModel[]>(
      `${CTransports}/schedule?limit=${limit}`,
      jwt
    );
  }
}
