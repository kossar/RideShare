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
    private readonly ITextSanitizer _textSanitizer;
    private readonly IPostCommitDispatcher _postCommitDispatcher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReviewService> _logger;

    public ReviewService(
        IUnitOfWork unitOfWork,
        TimeProvider? timeProvider = null,
        INotificationService? notificationService = null,
        ILogger<ReviewService>? logger = null,
        ITextSanitizer? textSanitizer = null,
        IPostCommitDispatcher? postCommitDispatcher = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ReviewService>.Instance;
        _textSanitizer = textSanitizer ?? TextSanitizer.Default;
        _postCommitDispatcher = postCommitDispatcher
            ?? new PostCommitDispatcher(unitOfWork, notificationService);
    }

    public async Task<ServiceResult<ReviewModel>> CreateAsync(
        CreateReviewRequest request,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default)
    {
        var preCheck = await _unitOfWork.Transports.GetReviewAccessInfoAsync(request.TransportId, cancellationToken);
        var preCheckUtcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var preValidation = ValidateReviewCreationAccess(preCheck, reviewerUserId, preCheckUtcNow);
        if (preValidation != null)
        {
            return preValidation;
        }

        var sanitizedComment = _textSanitizer.SanitizeOrNull(request.Comment);
        if (sanitizedComment != null && sanitizedComment.Length > CreateReviewRequestValidator.MaxCommentLength)
        {
            return ServiceResult.BadRequest<ReviewModel>(
                $"Comment cannot exceed {CreateReviewRequestValidator.MaxCommentLength} characters.");
        }

        var txResult = await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _unitOfWork.Transports.LockForReviewSubmissionAsync(request.TransportId, ct);

            var access = await _unitOfWork.Transports.GetReviewAccessInfoAsync(request.TransportId, ct);
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var lockedValidation = ValidateReviewCreationAccess(access, reviewerUserId, utcNow);
            if (lockedValidation != null)
            {
                return (
                    Failure: lockedValidation,
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false,
                    Access: (TransportReviewAccessInfo?)null);
            }

            var isReviewerNeedOwner = access!.NeedUserId == reviewerUserId;
            var revieweeUserId = isReviewerNeedOwner ? access.OfferUserId : access.NeedUserId;

            var (hasActiveReview, hasModeratedReview) = await _unitOfWork.Reviews.GetSubmissionBlockStateAsync(
                reviewerUserId,
                access.Id,
                ct);
            if (hasActiveReview)
            {
                return (
                    Failure: ServiceResult.Conflict<ReviewModel>("You have already reviewed this ride."),
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false,
                    Access: (TransportReviewAccessInfo?)null);
            }

            if (hasModeratedReview)
            {
                return (
                    Failure: ServiceResult.Conflict<ReviewModel>(
                        "Your review for this ride was removed by moderation and cannot be resubmitted."),
                    ReviewId: Guid.Empty,
                    CounterpartHadReviewed: false,
                    Access: (TransportReviewAccessInfo?)null);
            }

            var counterpartReview = await _unitOfWork.Reviews.GetCounterpartReviewForTransportAsync(
                access.Id,
                reviewerUserId,
                ct);

            var entity = Review.Create(
                reviewerUserId,
                revieweeUserId,
                access.Id,
                request.Rating,
                sanitizedComment);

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
                    CounterpartHadReviewed: false,
                    Access: (TransportReviewAccessInfo?)null);
            }

            return (
                Failure: (ServiceResult<ReviewModel>?)null,
                ReviewId: entity.Id,
                CounterpartHadReviewed: counterpartReview != null,
                Access: (TransportReviewAccessInfo?)access);
        }, cancellationToken);

        if (txResult.Failure != null)
        {
            return txResult.Failure;
        }

        var committedAccess = txResult.Access!;
        var committedReviewerIsNeedOwner = committedAccess.NeedUserId == reviewerUserId;
        var committedRevieweeUserId = committedReviewerIsNeedOwner
            ? committedAccess.OfferUserId
            : committedAccess.NeedUserId;
        var revieweeIsDeleted = committedReviewerIsNeedOwner
            ? committedAccess.OfferUserIsDeleted
            : committedAccess.NeedUserIsDeleted;
        if (!txResult.CounterpartHadReviewed && !revieweeIsDeleted)
        {
            var reviewerFullName = committedReviewerIsNeedOwner
                ? committedAccess.NeedUserFullName
                : committedAccess.OfferUserFullName;
            await NotifyCounterpartReviewSubmittedSafelyAsync(
                committedAccess,
                committedRevieweeUserId,
                reviewerFullName,
                cancellationToken);
        }

        var dto = await _unitOfWork.Reviews.GetDtoByIdAsync(txResult.ReviewId, cancellationToken);
        return ServiceResult.Ok(dto!);
    }

    private static ServiceResult<ReviewModel>? ValidateReviewCreationAccess(
        TransportReviewAccessInfo? access,
        Guid reviewerUserId,
        DateTime utcNow)
    {
        if (access == null)
        {
            return ServiceResult.NotFound<ReviewModel>("Ride match not found.");
        }

        if (access.NeedUserId != reviewerUserId && access.OfferUserId != reviewerUserId)
        {
            return ServiceResult.Forbidden<ReviewModel>("You can only review rides you participated in.");
        }

        var revieweeUserId = access.NeedUserId == reviewerUserId ? access.OfferUserId : access.NeedUserId;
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

        if (access.StartAt > utcNow)
        {
            return ServiceResult.Conflict<ReviewModel>("You can only review a ride after its departure time has passed.");
        }

        if (utcNow > access.StartAt + ReviewSubmissionWindow)
        {
            return ServiceResult.Conflict<ReviewModel>("The 14-day window to submit a review for this ride has expired.");
        }

        return null;
    }

    private Task NotifyCounterpartReviewSubmittedSafelyAsync(
        TransportReviewAccessInfo access,
        Guid revieweeUserId,
        string? reviewerFullName,
        CancellationToken cancellationToken)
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

        return _postCommitDispatcher.NotifyTemplatedSafelyAsync(
            revieweeUserId,
            ENotificationType.RideUpdated,
            template,
            $"/my-schedule?reviewTransportId={access.Id}",
            access.Id,
            _logger,
            $"Failed to notify counterpart {revieweeUserId} about review submitted for transport {access.Id}.",
            cancellationToken.IsCancellationRequested ? cancellationToken : CancellationToken.None);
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
}