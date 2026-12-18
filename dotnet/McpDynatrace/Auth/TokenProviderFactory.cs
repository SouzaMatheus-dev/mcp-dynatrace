using McpDynatrace.Services;

namespace McpDynatrace.Auth;

public static class TokenProviderFactory
{
    public static ITokenProvider Create(McpConfig config, HostAllowList allowList)
    {
        var mode = config.ResolveAuthMode();
        return mode switch
        {
            DynatraceAuthMode.ApiToken or DynatraceAuthMode.PlatformToken => new StaticTokenProvider(config, mode),
            DynatraceAuthMode.OAuthClientCredentials => new OAuthTokenProvider(config, allowList, handler: null, clientCredentials: true),
            _ => new OAuthTokenProvider(config, allowList, handler: null, clientCredentials: false),
        };
    }
}
