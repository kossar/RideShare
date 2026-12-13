namespace RideShare.Application.DTOs.Common;

public interface IHasOptionalId
{
    Guid? Id { get; }
}