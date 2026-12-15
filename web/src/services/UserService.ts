import type { PublicUserProfileModel } from "../api/types";
import { CUsers } from "../configuration";
import type { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export type ReviewRoleFilter = "Driver" | "Passenger";

export abstract class UserService {
  static async getPublicProfile(
    userId: string,
    jwt?: string | null,
    page = 1,
    pageSize = 10,
    signal?: AbortSignal,
    role?: ReviewRoleFilter | null
  ): Promise<IFetchResponse<PublicUserProfileModel>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (role) {
      params.set("role", role);
    }
    return BaseService.getResource<PublicUserProfileModel>(
      `${CUsers}/${encodeURIComponent(userId)}/public-profile?${params.toString()}`,
      jwt,
      signal
    );
  }
}
