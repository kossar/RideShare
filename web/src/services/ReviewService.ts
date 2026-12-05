import type { CreateReviewRequest, ReviewModel, UserRatingSummaryModel } from "../api/types";
import { CReviews } from "../configuration";
import { IFetchResponse } from "../types/IFetchResponse";
import { BaseService } from "./BaseService";

export abstract class ReviewService {
  static async create(
    payload: CreateReviewRequest,
    jwt: string
  ): Promise<IFetchResponse<ReviewModel>> {
    return BaseService.post<ReviewModel>(payload, CReviews, jwt);
  }

  static async getForUser(
    userId: string,
    limit = 20
  ): Promise<IFetchResponse<UserRatingSummaryModel>> {
    return BaseService.getResource<UserRatingSummaryModel>(
      `${CReviews}/user/${userId}?limit=${limit}`
    );
  }
}
