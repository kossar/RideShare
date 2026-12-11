using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Interfaces;
using RideShare.Domain.Entities;

namespace RideShare.Application.Services;

public class UserBlockService : IUserBlockService
{
    private readonly IUnitOfWork _unitOfWork;

    public UserBlockService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public Task<PagedResult<BlockedUserModel>> GetBlocksAsync(
        Guid blockerId,
        int page = PaginationParams.DefaultPage,
        int pageSize = PaginationParams.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var (normalizedPage, normalizedPageSize) = PaginationParams.Normalize(page, pageSize);
        return _unitOfWork.UserBlocks.GetPagedByBlockerAsync(
            blockerId,
            normalizedPage,
            normalizedPageSize,
            cancellationToken);
    }

    public async Task<ServiceResult<BlockedUserModel>> BlockUserAsync(
        Guid blockerId,
        CreateUserBlockRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.BlockedUserId == Guid.Empty)
        {
            return ServiceResult.BadRequest<BlockedUserModel>("BlockedUserId is required.");
        }

        if (request.BlockedUserId == blockerId)
        {
            return ServiceResult.BadRequest<BlockedUserModel>("You cannot block yourself.");
        }

        if (!await _unitOfWork.UserBlocks.ActiveUserExistsAsync(request.BlockedUserId, cancellationToken))
        {
            return ServiceResult.NotFound<BlockedUserModel>("User not found.");
        }

        if (await _unitOfWork.UserBlocks.IsBlockedAsync(blockerId, request.BlockedUserId, cancellationToken))
        {
            return ServiceResult.Conflict<BlockedUserModel>("You have already blocked this user.");
        }

        var entity = new UserBlock
        {
            BlockerId = blockerId,
            BlockedUserId = request.BlockedUserId
        };

        _unitOfWork.UserBlocks.Add(entity);
        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            return ServiceResult.Conflict<BlockedUserModel>("You have already blocked this user.");
        }

        var dto = await _unitOfWork.UserBlocks.GetDtoByIdAsync(entity.Id, blockerId, CancellationToken.None);
        return ServiceResult.Ok(dto!);
    }

    public async Task<ServiceResult<bool>> UnblockUserAsync(
        Guid blockerId,
        Guid blockedUserId,
        CancellationToken cancellationToken = default)
    {
        var block = await _unitOfWork.UserBlocks.GetActiveBlockAsync(blockerId, blockedUserId, cancellationToken);
        if (block == null)
        {
            return ServiceResult.NotFound<bool>("Block entry not found.");
        }

        _unitOfWork.UserBlocks.Remove(block);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok(true);
    }
}