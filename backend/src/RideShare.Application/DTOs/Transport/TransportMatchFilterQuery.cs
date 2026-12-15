using RideShare.Application.Common;
using RideShare.Application.DTOs.Common;
using RideShare.Application.Helpers;
using RideShare.Domain.Enums;

namespace RideShare.Application.DTOs.Transport;

public class TransportMatchFilterQuery : PagedQueryParams
{
    [QueryParamName("status")]
    [OpenApiStringEnum(typeof(ETransportStatus))]
    public string? Status { get; set; }

    public ETransportStatus? ParseStatus() =>
        EnumParsingHelper.ParseOptionalNamed<ETransportStatus>(Status);
}