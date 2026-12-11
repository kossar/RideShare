using System.Text;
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
    private readonly IUnitOfWork _unitOfWork;

    public ReviewService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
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

        var revieweeUserId = access.NeedUserId == reviewerUserId ? access.OfferUserId : access.NeedUserId;
        if (revieweeUserId == reviewerUserId)
        {
            return ServiceResult.BadRequest<ReviewModel>("You cannot review yourself.");
        }

        if (access.Status != ETransportStatus.Accepted && access.Status != ETransportStatus.Completed)
        {
            return ServiceResult.Conflict<ReviewModel>("You can only review accepted or completed rides.");
        }

        if (access.StartAt > DateTime.UtcNow)
        {
            return ServiceResult.Conflict<ReviewModel>("You can only review a ride after its departure time has passed.");
        }

        if (await _unitOfWork.Reviews.ExistsAsync(reviewerUserId, access.Id, cancellationToken))
        {
            return ServiceResult.Conflict<ReviewModel>("You have already reviewed this ride.");
        }

        var sanitizedComment = SanitizeComment(request.Comment);
        if (sanitizedComment != null && sanitizedComment.Length > CreateReviewRequestValidator.MaxCommentLength)
        {
            return ServiceResult.BadRequest<ReviewModel>(
                $"Comment cannot exceed {CreateReviewRequestValidator.MaxCommentLength} characters.");
        }

        var entity = new Review
        {
            ReviewerId = reviewerUserId,
            RevieweeId = revieweeUserId,
            TransportId = access.Id,
            Rating = request.Rating,
            Comment = sanitizedComment
        };

        _unitOfWork.Reviews.Add(entity);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            _unitOfWork.Detach(entity);
            return ServiceResult.Conflict<ReviewModel>("You have already reviewed this ride.");
        }

        var dto = await _unitOfWork.Reviews.GetDtoByIdAsync(entity.Id, cancellationToken);
        return ServiceResult.Ok(dto!);
    }

    public Task<UserRatingSummaryModel> GetForUserAsync(
        Guid userId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.Reviews.GetSummaryForUserAsync(userId, normalizedPage, normalizedPageSize, cancellationToken);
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