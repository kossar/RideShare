import type { CreateReviewRequest, ReviewModel, UserRatingSummaryModel } from "../api/types";
import { CReviews } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";
import type { ReviewRoleFilter } from "./UserService";

export abstract class ReviewService {
  static async create(
    payload: CreateReviewRequest,
    jwt: string
  ): Promise<IFetchResponse<ReviewModel>> {
    return BaseService.post<ReviewModel>(payload, CReviews, jwt);
  }

  static async getForUser(
    userId: string,
    page = 1,
    pageSize = 20,
    role?: ReviewRoleFilter | null
  ): Promise<IFetchResponse<UserRatingSummaryModel>> {
    const params = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (role) {
      params.set("role", role);
    }
    return BaseService.getResource<UserRatingSummaryModel>(
      `${CReviews}/user/${encodeURIComponent(userId)}?${params.toString()}`
    );
  }
}
