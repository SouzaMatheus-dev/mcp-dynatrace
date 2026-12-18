namespace McpDynatrace.Auth;

public sealed record AuthHeader(string Scheme, string Parameter);

public interface ITokenProvider
{
    string Mode { get; }

    Task<AuthHeader> GetAuthorizationAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken);
}
