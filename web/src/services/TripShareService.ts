import type { PublicTripShareModel } from "../api/types";
import { CTripShares } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class TripShareService {
  static async getByToken(
    token: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<PublicTripShareModel>> {
    return BaseService.getResource<PublicTripShareModel>(
      `${CTripShares}/${encodeURIComponent(token)}`,
      null,
      signal
    );
  }
}
