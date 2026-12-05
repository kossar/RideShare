using System.Text;
using RideShare.Application.DTOs.Review;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;

namespace RideShare.Application.Services;

public class ReviewService : IReviewService
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 50;
    private readonly IUnitOfWork _unitOfWork;

    public ReviewService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<TransportActionResult<ReviewModel>> CreateAsync(
        CreateReviewRequest request,
        Guid reviewerUserId,
        CancellationToken cancellationToken = default)
    {
        var access = await _unitOfWork.Transports.GetReviewAccessInfoAsync(request.TransportId, cancellationToken);
        if (access == null)
        {
            return TransportActionResult.NotFound<ReviewModel>("Ride match not found.");
        }

        if (access.NeedUserId != reviewerUserId && access.OfferUserId != reviewerUserId)
        {
            return TransportActionResult.Forbidden<ReviewModel>("You can only review rides you participated in.");
        }

        var revieweeUserId = access.NeedUserId == reviewerUserId ? access.OfferUserId : access.NeedUserId;
        if (revieweeUserId == reviewerUserId)
        {
            return TransportActionResult.BadRequest<ReviewModel>("You cannot review yourself.");
        }

        if (access.Status != ETransportStatus.Accepted && access.Status != ETransportStatus.Completed)
        {
            return TransportActionResult.Conflict<ReviewModel>("You can only review accepted or completed rides.");
        }

        if (access.StartAt > DateTime.UtcNow)
        {
            return TransportActionResult.Conflict<ReviewModel>("You can only review a ride after its departure time has passed.");
        }

        if (await _unitOfWork.Reviews.ExistsAsync(reviewerUserId, access.Id, cancellationToken))
        {
            return TransportActionResult.Conflict<ReviewModel>("You have already reviewed this ride.");
        }

        var sanitizedComment = SanitizeComment(request.Comment);
        if (sanitizedComment != null && sanitizedComment.Length > CreateReviewRequestValidator.MaxCommentLength)
        {
            return TransportActionResult.BadRequest<ReviewModel>(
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
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await _unitOfWork.Reviews.GetDtoByIdAsync(entity.Id, cancellationToken);
        return TransportActionResult.Ok(dto!);
    }

    public Task<UserRatingSummaryModel> GetForUserAsync(
        Guid userId,
        int limit = DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var clamped = limit <= 0 ? DefaultLimit : Math.Min(limit, MaxLimit);
        return _unitOfWork.Reviews.GetSummaryForUserAsync(userId, clamped, cancellationToken);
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