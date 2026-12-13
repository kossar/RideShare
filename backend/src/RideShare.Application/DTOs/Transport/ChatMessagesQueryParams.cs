using System.ComponentModel;
using RideShare.Application.Common;

namespace RideShare.Application.DTOs.Transport;

public class ChatMessagesQueryParams
{
    [QueryParamName("limit")]
    [DefaultValue(100)]
    public int Limit { get; set; } = 100;

    [QueryParamName("before")]
    public Guid? Before { get; set; }

    [QueryParamName("after")]
    public Guid? After { get; set; }
}