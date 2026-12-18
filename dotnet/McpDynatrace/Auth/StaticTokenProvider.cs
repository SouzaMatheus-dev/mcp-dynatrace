using McpDynatrace.Services;

namespace McpDynatrace.Auth;

public sealed class StaticTokenProvider : ITokenProvider
{
    private readonly AuthHeader _header;

    public StaticTokenProvider(McpConfig config, DynatraceAuthMode mode)
    {
        Mode = mode == DynatraceAuthMode.ApiToken ? "api-token" : "platform-token";
        if (mode == DynatraceAuthMode.ApiToken)
        {
            if (string.IsNullOrWhiteSpace(config.ApiToken))
            {
                throw new InvalidOperationException("DT_API_TOKEN é obrigatório no modo Managed/Classic.");
            }

            _header = new AuthHeader("Api-Token", config.ApiToken);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(config.PlatformToken))
            {
                throw new InvalidOperationException("DT_PLATFORM_TOKEN é obrigatório neste modo.");
            }

            _header = new AuthHeader("Bearer", config.PlatformToken);
        }
    }

    public string Mode { get; }

    public Task<AuthHeader> GetAuthorizationAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken) =>
        Task.FromResult(_header);
}
