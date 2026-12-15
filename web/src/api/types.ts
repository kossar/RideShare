import type { components, paths } from "./generated";

export type ApiPaths = paths;
export type ApiSchemas = components["schemas"];

export type LoginRequest = ApiSchemas["RideShare.Application.DTOs.Identity.Login"];
export type RegisterRequest = ApiSchemas["RideShare.Application.DTOs.Identity.Register"];
export type JwtResponse = ApiSchemas["RideShare.Application.DTOs.Identity.JwtResponse"];
export type RefreshTokenRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.RefreshTokenRequest"];
export type LogoutRequest = ApiSchemas["RideShare.Application.DTOs.Identity.LogoutRequest"];
export type SessionModel = ApiSchemas["RideShare.Application.DTOs.Identity.SessionModel"];
export type UserProfileResponse = ApiSchemas["RideShare.Application.DTOs.Identity.UserProfile"];
export type Chattiness = NonNullable<UserProfileResponse["chattiness"]>;
export type MusicPreference = NonNullable<UserProfileResponse["musicPreference"]>;
export type AvatarResponse = ApiSchemas["RideShare.Application.DTOs.Identity.AvatarResponse"];
export type PublicUserProfileModel =
  ApiSchemas["RideShare.Application.DTOs.Identity.PublicUserProfileModel"];
export type UpdateProfileRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.UpdateProfileRequest"];
export type ChangePasswordRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.ChangePasswordRequest"];
export type ForgotPasswordRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.ForgotPasswordRequest"];
export type ResetPasswordRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.ResetPasswordRequest"];
export type ConfirmEmailRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.ConfirmEmailRequest"];
export type BlockedUserModel = ApiSchemas["RideShare.Application.DTOs.Identity.BlockedUserModel"];
export type CreateUserBlockRequest =
  ApiSchemas["RideShare.Application.DTOs.Identity.CreateUserBlockRequest"];
export type AccountDataExportModel =
  ApiSchemas["RideShare.Application.DTOs.Identity.AccountDataExportModel"];
export type MessageResponse = ApiSchemas["RideShare.Application.DTOs.Common.Message"];

export type PosterContactModel = ApiSchemas["RideShare.Application.DTOs.Ad.PosterContactModel"];
export type CloneTransportAdRequest =
  ApiSchemas["RideShare.Application.DTOs.Ad.CloneTransportAdRequest"];
export type MatchedStopModel = ApiSchemas["RideShare.Application.DTOs.Ad.MatchedStopModel"];
export type TransportAdListModel = ApiSchemas["RideShare.Application.DTOs.Ad.TransportAdListModel"];
export type TransportOfferQueryParams = NonNullable<
  ApiPaths["/api/v1/TransportOffers"]["get"]["parameters"]["query"]
>;
export type DepartureTimeWindow = NonNullable<
  TransportOfferQueryParams["DepartureWindows"]
>[number];
export type TransportNeedModel =
  ApiSchemas["RideShare.Application.DTOs.TransportNeed.TransportNeedModel"];
export type CreateUpdateTransportNeedModel =
  ApiSchemas["RideShare.Application.DTOs.TransportNeed.CreateUpdateTransportNeedModel"];
export type UpdateTransportNeedRequest =
  ApiSchemas["RideShare.Application.DTOs.TransportNeed.UpdateTransportNeedRequest"];
export type TransportOfferModel =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.TransportOfferModel"];
export type PaymentMethod = TransportOfferModel["acceptedPaymentMethods"][number];
export type CreateUpdateTransportOfferModel =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.CreateUpdateTransportOfferModel"];
export type UpdateTransportOfferRequest =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.UpdateTransportOfferRequest"];
export type StopLocationModel =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.StopLocationModel"];
export type ConfirmedPassengerModel =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.ConfirmedPassengerModel"];
export type JoinOfferWaitlistRequest =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.JoinOfferWaitlistRequest"];
export type OfferWaitlistEntryModel =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.OfferWaitlistEntryModel"];
export type CreateUpdateLocationModel =
  ApiSchemas["RideShare.Application.DTOs.Location.CreateUpdateLocationModel"];
export type LocationModel = ApiSchemas["RideShare.Application.DTOs.Location.LocationModel"];
export type MaskedLocationModel =
  ApiSchemas["RideShare.Application.DTOs.Location.MaskedLocationModel"];
export type GeocodeSuggestionModel =
  ApiSchemas["RideShare.Application.DTOs.Location.GeocodeSuggestionModel"];
export type VehicleModel = ApiSchemas["RideShare.Application.DTOs.Vehicle.VehicleModel"];
export type MaskedVehicleModel =
  ApiSchemas["RideShare.Application.DTOs.Vehicle.MaskedVehicleModel"];
export type CreateUpdateVehicleModel =
  ApiSchemas["RideShare.Application.DTOs.Vehicle.CreateUpdateVehicleModel"];
export type UpdateVehicleRequest =
  ApiSchemas["RideShare.Application.DTOs.Vehicle.UpdateVehicleRequest"];

export type TransportMatchModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.TransportMatchModel"];
export type RideCheckInModel = ApiSchemas["RideShare.Application.DTOs.Transport.RideCheckInModel"];
export type CheckInTransportRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.CheckInTransportRequest"];
export type RideCheckInUpdatedEvent =
  ApiSchemas["RideShare.Application.DTOs.Transport.RideCheckInUpdatedEvent"];
export type LiveLocationModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.LiveLocationModel"];
export type RideLocationUpdatedEvent =
  ApiSchemas["RideShare.Application.DTOs.Transport.RideLocationUpdatedEvent"];
export type UpdateLiveLocationRequest =
  ApiSchemas["RideShare.Application.DTOs.TransportOffer.UpdateLiveLocationRequest"];
export type CancelTransportRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.CancelTransportRequest"];
export type ReportNoShowRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.ReportNoShowRequest"];
export type DisputeNoShowRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.DisputeNoShowRequest"];
export type ScheduleItemModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.ScheduleItemModel"];
export type ScheduleNeedsActionCountModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.ScheduleNeedsActionCountModel"];
export type FrequentRouteModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.FrequentRouteModel"];
export type OfferForNeedRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.OfferForNeedRequest"];
export type RequestForOfferRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.RequestForOfferRequest"];
export type UpdateTransportRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.UpdateTransportRequest"];
export type ChatMessageModel = ApiSchemas["RideShare.Application.DTOs.Transport.ChatMessageModel"];
export type ChatMessagesResponse =
  ApiSchemas["RideShare.Application.DTOs.Transport.ChatMessagesResponse"];
export type ConversationSummaryModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.ConversationSummaryModel"];
export type ConversationsResponse =
  ApiSchemas["RideShare.Application.DTOs.Transport.ConversationsResponse"];
export type BroadcastOfferMessageResponse =
  ApiSchemas["RideShare.Application.DTOs.Transport.BroadcastOfferMessageResponse"];
export type MarkChatMessagesReadResponse =
  ApiSchemas["RideShare.Application.DTOs.Transport.MarkChatMessagesReadResponse"];
export type SendChatMessageRequest =
  ApiSchemas["RideShare.Application.DTOs.Transport.SendChatMessageRequest"];
export type MatchStatusChangedEvent =
  ApiSchemas["RideShare.Application.DTOs.Transport.MatchStatusChangedEvent"];
export type TripShareLinkModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.TripShareLinkModel"];
export type PublicTripShareModel =
  ApiSchemas["RideShare.Application.DTOs.Transport.PublicTripShareModel"];

export type FaqItemModel = ApiSchemas["RideShare.Application.DTOs.Faq.FaqItemModel"];
export type CreateUpdateFaqRequest =
  ApiSchemas["RideShare.Application.DTOs.Faq.CreateUpdateFaqRequest"];

export type NotificationModel =
  ApiSchemas["RideShare.Application.DTOs.Notification.NotificationModel"];
export type NotificationsResponse =
  ApiSchemas["RideShare.Application.DTOs.Notification.NotificationsResponse"];
export type MarkAllReadResponse =
  ApiSchemas["RideShare.Application.DTOs.Notification.MarkAllReadResponse"];
export type NotificationPreferenceModel =
  ApiSchemas["RideShare.Application.DTOs.Notification.NotificationPreferenceModel"];
export type NotificationPreferencesResponse =
  ApiSchemas["RideShare.Application.DTOs.Notification.NotificationPreferencesResponse"];
export type NotificationPreferenceItemRequest =
  ApiSchemas["RideShare.Application.DTOs.Notification.NotificationPreferenceItemRequest"];
export type UpdateNotificationPreferencesRequest =
  ApiSchemas["RideShare.Application.DTOs.Notification.UpdateNotificationPreferencesRequest"];
export type UserDeviceModel = ApiSchemas["RideShare.Application.DTOs.Device.UserDeviceModel"];
export type RegisterDeviceRequest =
  ApiSchemas["RideShare.Application.DTOs.Device.RegisterDeviceRequest"];

export type SavedAlertModel = ApiSchemas["RideShare.Application.DTOs.Alert.SavedAlertModel"];
export type CreateSavedAlertRequest =
  ApiSchemas["RideShare.Application.DTOs.Alert.CreateSavedAlertRequest"];
export type UpdateSavedAlertRequest =
  ApiSchemas["RideShare.Application.DTOs.Alert.UpdateSavedAlertRequest"];
export type SetSavedAlertActiveRequest =
  ApiSchemas["RideShare.Application.DTOs.Alert.SetSavedAlertActiveRequest"];

export type CreateReviewRequest =
  ApiSchemas["RideShare.Application.DTOs.Review.CreateReviewRequest"];
export type ReviewModel = ApiSchemas["RideShare.Application.DTOs.Review.ReviewModel"];
export type UserRatingSummaryModel =
  ApiSchemas["RideShare.Application.DTOs.Review.UserRatingSummaryModel"];

export type CreateReportRequest =
  ApiSchemas["RideShare.Application.DTOs.Moderation.CreateReportRequest"];
export type ReportCategory = CreateReportRequest["category"];
export type ResolveReportRequest =
  ApiSchemas["RideShare.Application.DTOs.Moderation.ResolveReportRequest"];
export type ReportModel = ApiSchemas["RideShare.Application.DTOs.Moderation.ReportModel"];
export type AdminUserModel = ApiSchemas["RideShare.Application.DTOs.Moderation.AdminUserModel"];
