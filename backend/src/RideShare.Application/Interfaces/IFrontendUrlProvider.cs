namespace RideShare.Application.Interfaces;

public interface IFrontendUrlProvider
{
    string BaseUrl { get; }

    string BuildUrl(string relativePath, params (string Key, string Value)[] queryParameters);
}