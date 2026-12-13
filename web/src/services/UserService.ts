import type { PublicUserProfileModel } from "../api/types";
import { CUsers } from "../configuration";
import type { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class UserService {
  static async getPublicProfile(
    userId: string,
    jwt?: string | null,
    page = 1,
    pageSize = 10,
    signal?: AbortSignal
  ): Promise<IFetchResponse<PublicUserProfileModel>> {
    return BaseService.getResource<PublicUserProfileModel>(
      `${CUsers}/${encodeURIComponent(userId)}/public-profile?page=${page}&pageSize=${pageSize}`,
      jwt,
      signal
    );
  }
}
