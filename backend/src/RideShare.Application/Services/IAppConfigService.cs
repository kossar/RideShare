using RideShare.Application.DTOs.App;

namespace RideShare.Application.Services;

public interface IAppConfigService
{
    AppClientConfigModel GetClientConfig();
}