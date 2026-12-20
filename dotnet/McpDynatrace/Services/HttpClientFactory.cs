using System.Net;

namespace McpDynatrace.Services;

internal static class HttpClientFactory
{
    public static SocketsHttpHandler CreateHandler(bool allowAutoRedirect) =>
        new()
        {
            AllowAutoRedirect = allowAutoRedirect,
            UseProxy = true,
            Proxy = HttpClient.DefaultProxy,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
        };
}
