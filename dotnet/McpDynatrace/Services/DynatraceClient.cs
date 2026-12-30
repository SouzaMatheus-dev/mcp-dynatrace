using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using McpDynatrace.Auth;

namespace McpDynatrace.Services;

public sealed class DynatraceClient
{
    public static readonly string[] AllScopes =
    [
        "app-engine:apps:run",
        "storage:events:read",
        "storage:user.events:read",
        "storage:buckets:read",
        "storage:security.events:read",
        "storage:entities:read",
        "storage:smartscape:read",
        "storage:logs:read",
        "storage:metrics:read",
        "storage:bizevents:read",
        "storage:spans:read",
        "storage:system:read",
        "storage:files:read",
        "app-settings:objects:read",
        "davis-copilot:nl2dql:execute",
        "davis-copilot:dql2nl:execute",
        "davis-copilot:conversations:execute",
        "davis:analyzers:read",
        "davis:analyzers:execute",
        "email:emails:send",
        "storage:events:write",
        "document:documents:read",
        "document:documents:write",
    ];

    private readonly ITokenProvider _tokens;
    private readonly HostAllowList _allowList;
    private readonly HttpClient _http;

    public DynatraceClient(McpConfig config, ITokenProvider tokens, HostAllowList allowList, HttpMessageHandler? handler = null)
    {
        Config = config;
        _tokens = tokens;
        _allowList = allowList;
        _http = new HttpClient(handler ?? HttpClientFactory.CreateHandler(allowAutoRedirect: false), disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("McpDynatrace/0.2.4");
    }

    public McpConfig Config { get; }

    public void EnsurePlatform(string toolName)
    {
        if (!Config.IsPlatform)
        {
            throw new InvalidOperationException(
                $"A ferramenta '{toolName}' exige Dynatrace SaaS Platform/Grail e não está disponível no Managed/Classic.");
        }
    }

    public Task<string> PlatformGetAsync(string path, IDictionary<string, string?>? query = null, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get, new Uri(Config.EnvironmentUri, path.TrimStart('/')), query, body: null, cancellationToken);

    public Task<string> PlatformPostAsync(string path, object? body, IDictionary<string, string?>? query = null, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, new Uri(Config.EnvironmentUri, path.TrimStart('/')), query, body, cancellationToken);

    public Uri ResolveEndpointUri(string relativePath) => Config.ResolveEndpointUri(relativePath);

    public Task<string> EnvGetAsync(string path, IDictionary<string, string?>? query = null, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Get, ResolveEndpointUri(path), query, body: null, cancellationToken);

    public Task<string> EnvPostAsync(string path, object? body, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, ResolveEndpointUri(path), query: null, body, cancellationToken);

    public async Task<string> SendAsync(HttpMethod method, Uri uri, IDictionary<string, string?>? query, object? body, CancellationToken cancellationToken)
    {
        if (query is { Count: > 0 })
        {
            var builder = new UriBuilder(uri);
            var pairs = query.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}");
            builder.Query = string.Join("&", pairs);
            uri = builder.Uri;
        }

        _allowList.EnsureAllowed(uri);
        using var request = new HttpRequestMessage(method, uri);
        var auth = await _tokens.GetAuthorizationAsync(AllScopes, cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue(auth.Scheme, auth.Parameter);
        if (body is not null)
        {
            var json = body is string s ? s : JsonSerializer.Serialize(body, JsonUtil.Options);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using var response = await _http.SendAsync(request, cancellationToken);
        if ((int)response.StatusCode is >= 300 and < 400)
        {
            var location = response.Headers.Location;
            if (location is not null)
            {
                _allowList.EnsureAllowed(location.IsAbsoluteUri ? location : new Uri(uri, location));
            }

            throw new InvalidOperationException("Redirecionamento HTTP recusado.");
        }

        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        payload = SecretRedactor.Redact(payload);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"HTTP {(int)response.StatusCode} {response.ReasonPhrase} em {uri.AbsolutePath}. " +
                ScopeHint((int)response.StatusCode, uri.AbsolutePath) +
                payload);
        }

        if (payload.Length > Config.MaxResponseBytes)
        {
            payload = payload[..Config.MaxResponseBytes] +
                      $"\n[truncated] Exibidos {Config.MaxResponseBytes} bytes. Refine a consulta ou reduza o período.";
        }

        return string.IsNullOrWhiteSpace(payload) ? "{\"ok\":true}" : payload;
    }

    private static string ScopeHint(int status, string path)
    {
        if (status is not (401 or 403))
        {
            return "";
        }

        if (path.Contains("/problems", StringComparison.OrdinalIgnoreCase))
        {
            return "Escopo provável: environment-api:problems:read. ";
        }

        if (path.Contains("/query", StringComparison.OrdinalIgnoreCase))
        {
            return "Escopo provável: storage:logs:read / storage:spans:read / storage:metrics:read e permissão no bucket Grail. ";
        }

        return "Confira os escopos do token OAuth/SSO já configurado; o MCP não troca o mecanismo de autenticação. ";
    }
}
