using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class ReviewService : IReviewService
{
    public static readonly TimeSpan ReviewSubmissionWindow = TimeSpan.FromDays(14);

    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService? _notificationService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReviewService> _logger;

    public ReviewService(
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null,
        INotificationService? notificationService = null,
        ILogger<ReviewService>? logger = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _notificationService = notificationService;
        _logger = logger ?? NullLogger<ReviewService>.Instance;
    }

    public async Task<ServiceResult<ReviewModel>> CreateAsync(
        CreateReviewRequest request,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetReviewAccessInfoAsync(request.TransportId, cancellationToken);
        if (access == null)
        {
            return ServiceResult.NotFound<ReviewModel>("Ride match not found.");
        }

        if (access.NeedUserId != reviewerUserId && access.OfferUserId != reviewerUserId)
        {
            return ServiceResult.Forbidden<ReviewModel>("You can only review rides you participated in.");
        }

        var isReviewerNeedOwner = access.NeedUserId == reviewerUserId;
        var revieweeUserId = isReviewerNeedOwner ? access.OfferUserId : access.NeedUserId;
        if (revieweeUserId == reviewerUserId)
        {
            return ServiceResult.BadRequest<ReviewModel>("You cannot review yourself.");
        }

        if (access.Status == ETransportStatus.NoShow)
        {
            return ServiceResult.Conflict<ReviewModel>("You cannot review a ride marked as no-show.");
        }

        if (access.Status != ETransportStatus.Accepted && access.Status != ETransportStatus.Completed)
        {
            return ServiceResult.Conflict<ReviewModel>("You can only review accepted or completed rides.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        if (access.StartAt > utcNow)
        {
            return ServiceResult.Conflict<ReviewModel>("You can only review a ride after its departure time has passed.");
        }

        if (utcNow > access.StartAt + ReviewSubmissionWindow)
        {
            return ServiceResult.Conflict<ReviewModel>("The 14-day window to submit a review for this ride has expired.");
        }

        var sanitizedComment = SanitizeComment(request.Comment);
        if (sanitizedComment != null && sanitizedComment.Length > CreateReviewRequestValidator.MaxCommentLength)
        {
            return ServiceResult.BadRequest<ReviewModel>(
                $"Comment cannot exceed {CreateReviewRequestValidator.MaxCommentLength} characters.");
        }

        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.Transports.LockForReviewSubmissionAsync(access.Id, ct);

            var (hasActiveReview, hasModeratedReview) = await _unitOfWork.Reviews.GetSubmissionBlockStateAsync(
                reviewerUserId,
                access.Id,
                ct);
            if (hasActiveReview)
            {
                return (
                    Failure: ServiceResult.Conflict<ReviewModel>("You have already reviewed this ride."),
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false);
            }

            if (hasModeratedReview)
            {
                return (
                    Failure: ServiceResult.Conflict<ReviewModel>(
                        "Your review for this ride was removed by moderation and cannot be resubmitted."),
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false);
            }

            var counterpartReview = await _unitOfWork.Reviews.GetCounterpartReviewForTransportAsync(
                access.Id,
                reviewerUserId,
                ct);

            var entity = new Review
            {
                ReviewerId = reviewerUserId,
                RevieweeId = revieweeUserId,
                TransportId = access.Id,
                Rating = request.Rating,
                Comment = sanitizedComment
            };

            if (counterpartReview != null)
            {
                counterpartReview.Publish(utcNow);
                entity.Publish(utcNow);
            }

            _unitOfWork.Reviews.Add(entity);
            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
            catch (UniqueConstraintViolationException)
            {
                _unitOfWork.Detach(entity);
                return (
                    Failure: ServiceResult.Conflict<ReviewModel>("You have already reviewed this ride."),
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false);
            }

            return (Failure: (ServiceResult<ReviewModel>?)null, ReviewId: entity.Id, CounterpartHadReviewed: counterpartReview != null);
        }, cancellationToken);

        if (txResult.Failure != null)
        {
            return txResult.Failure;
        }

        var revieweeIsDeleted = isReviewerNeedOwner ? access.OfferUserIsDeleted : access.NeedUserIsDeleted;
        if (!txResult.CounterpartHadReviewed && !revieweeIsDeleted && _notificationService != null)
        {
            var reviewerFullName = isReviewerNeedOwner ? access.NeedUserFullName : access.OfferUserFullName;
            await NotifyCounterpartReviewSubmittedSafelyAsync(
                access,
                revieweeUserId,
                reviewerFullName,
                cancellationToken);
        }

        var dto = await _unitOfWork.Reviews.GetDtoByIdAsync(txResult.ReviewId, cancellationToken);
        return ServiceResult.Ok(dto!);
    }

    private async Task NotifyCounterpartReviewSubmittedSafelyAsync(
        TransportReviewAccessInfo access,
        Guid revieweeUserId,
        string? reviewerFullName,
        CancellationToken cancellationToken)
    {
        try
        {
            var templateParams = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(access.OriginCity) && !string.IsNullOrWhiteSpace(access.DestinationCity))
            {
                templateParams["originCity"] = access.OriginCity.Trim();
                templateParams["destinationCity"] = access.DestinationCity.Trim();
            }

            if (!string.IsNullOrWhiteSpace(reviewerFullName))
            {
                templateParams["counterpartName"] = reviewerFullName.Trim();
            }

            var template = new NotificationTemplate(
                NotificationContentKey.CounterpartReviewSubmitted,
                templateParams);

            await _notificationService!.NotifyTemplatedAsync(
                revieweeUserId,
                ENotificationType.RideUpdated,
                template,
                $"/my-schedule?reviewTransportId={access.Id}",
                access.Id,
                CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _unitOfWork.ClearChangeTracker();
            _logger.LogWarning(
                ex,
                "Failed to notify counterpart {RevieweeUserId} about review submitted for transport {TransportId}.",
                revieweeUserId,
                access.Id);
        }
    }

    public async Task<ServiceResult<UserRatingSummaryModel>> GetForUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        Guid? viewerUserId = null,
        ReviewRoleFilter? role = null,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || !await _unitOfWork.Users.IsActiveAsync(userId, cancellationToken))
        {
            return ServiceResult.NotFound<UserRatingSummaryModel>("User not found.");
        }

        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        var summary = await _unitOfWork.Reviews.GetSummaryForUserAsync(
            userId,
            normalizedPage,
            normalizedPageSize,
            includeReviewerLastName: viewerUserId.HasValue,
            role: role,
            cancellationToken);
        return ServiceResult.Ok(summary);
    }

    public Task<(double? AverageRating, int ReviewCount)> GetRatingStatsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.Reviews.GetRatingStatsForUserAsync(userId, cancellationToken);

    private static string? SanitizeComment(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (ch == '\n' || !char.IsControl(ch))
            {
                sb.Append(ch);
            }
        }

        var trimmed = sb.ToString().Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}