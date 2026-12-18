using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McpDynatrace.Services;

namespace McpDynatrace.Auth;

public sealed class OAuthTokenProvider : ITokenProvider
{
    private readonly McpConfig _config;
    private readonly HostAllowList _allowList;
    private readonly HttpClient _http;
    private readonly ProtectedTokenCache _cache;
    private readonly bool _clientCredentials;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private Uri? _ssoBase;

    public OAuthTokenProvider(McpConfig config, HostAllowList allowList, HttpMessageHandler? handler, bool clientCredentials)
    {
        _config = config;
        _allowList = allowList;
        _clientCredentials = clientCredentials;
        _http = new HttpClient(handler ?? new HttpClientHandler(), disposeHandler: handler is null)
        {
            Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds),
        };
        _cache = new ProtectedTokenCache($"{config.EffectiveClientId}@{config.EnvironmentUri.Host}");
        Mode = clientCredentials ? "oauth-client-credentials" : "oauth-authorization-code";
    }

    public string Mode { get; }

    public async Task<AuthHeader> GetAuthorizationAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        var cached = _cache.Read();
        if (cached is not null && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return new AuthHeader("Bearer", cached.AccessToken);
        }

        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            cached = _cache.Read();
            if (cached is not null && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2))
            {
                return new AuthHeader("Bearer", cached.AccessToken);
            }

            if (cached?.RefreshToken is not null && !_clientCredentials)
            {
                var refreshed = await RequestTokenAsync(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["client_id"] = _config.EffectiveClientId,
                    ["refresh_token"] = cached.RefreshToken,
                    ["scope"] = string.Join(' ', scopes),
                }, cancellationToken);
                if (refreshed is not null)
                {
                    Store(refreshed, scopes);
                    return new AuthHeader("Bearer", refreshed.AccessToken);
                }

                _cache.Clear();
            }

            var token = _clientCredentials
                ? await ClientCredentialsAsync(scopes, cancellationToken)
                : await AuthorizationCodeAsync(scopes, cancellationToken);
            Store(token, scopes);
            return new AuthHeader("Bearer", token.AccessToken);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task<CachedToken> ClientCredentialsAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_config.OAuthClientSecret))
        {
            throw new InvalidOperationException("OAuth client credentials exige DT_OAUTH_CLIENT_SECRET.");
        }

        return await RequestTokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _config.EffectiveClientId,
            ["client_secret"] = _config.OAuthClientSecret,
            ["scope"] = string.Join(' ', scopes),
        }, cancellationToken) ?? throw new InvalidOperationException("Falha no client credentials Dynatrace.");
    }

    private async Task<CachedToken> AuthorizationCodeAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken)
    {
        var sso = await GetSsoBaseAsync(cancellationToken);
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(46));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var port = GetFreePort();
        var redirect = $"http://localhost:{port}/auth/login";

        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        listener.Start();

        var auth = new UriBuilder(new Uri(sso, "/oauth2/authorize"))
        {
            Query = string.Join("&",
                $"client_id={Uri.EscapeDataString(_config.EffectiveClientId)}",
                $"redirect_uri={Uri.EscapeDataString(redirect)}",
                $"state={Uri.EscapeDataString(state)}",
                "response_type=code",
                "code_challenge_method=S256",
                $"code_challenge={challenge}",
                $"scope={Uri.EscapeDataString(string.Join(' ', scopes))}"),
        }.Uri;

        Console.Error.WriteLine();
        Console.Error.WriteLine("SSO Dynatrace — abra o navegador se ele não abrir automaticamente:");
        Console.Error.WriteLine(auth);
        Console.Error.WriteLine();
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = auth.ToString(),
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Não foi possível abrir o navegador: " + ex.Message);
        }

        var context = await listener.GetContextAsync().WaitAsync(cancellationToken);
        var query = ParseQuery(context.Request.Url!);
        var html = "<html><body><h2>Autorização concluída</h2><p>Pode fechar esta aba.</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.OutputStream.Write(bytes);
        context.Response.Close();
        listener.Stop();

        if (query.TryGetValue("error", out var oauthError))
        {
            query.TryGetValue("error_description", out var description);
            throw new InvalidOperationException($"OAuth error: {oauthError} {description}");
        }

        if (!query.TryGetValue("state", out var returnedState) || !string.Equals(returnedState, state, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OAuth state inválido (possível CSRF).");
        }

        if (!query.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("OAuth sem authorization code.");
        }
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = _config.EffectiveClientId,
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["code_verifier"] = verifier,
        };
        if (!string.IsNullOrWhiteSpace(_config.OAuthClientSecret))
        {
            form["client_secret"] = _config.OAuthClientSecret;
        }

        return await RequestTokenAsync(form, cancellationToken)
            ?? throw new InvalidOperationException("Falha ao trocar o code por token Dynatrace.");
    }

    private async Task<CachedToken?> RequestTokenAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        var sso = await GetSsoBaseAsync(cancellationToken);
        var tokenUri = new Uri(sso, "/sso/oauth2/token");
        _allowList.EnsureAllowed(tokenUri);
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(tokenUri, content, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(payload);
        if (!doc.RootElement.TryGetProperty("access_token", out var access) || access.ValueKind != JsonValueKind.String)
        {
            Console.Error.WriteLine(SecretRedactor.Redact(payload));
            return null;
        }

        var expires = doc.RootElement.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 300;
        return new CachedToken
        {
            AccessToken = access.GetString()!,
            RefreshToken = doc.RootElement.TryGetProperty("refresh_token", out var refresh) ? refresh.GetString() : null,
            ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expires),
            Scope = doc.RootElement.TryGetProperty("scope", out var scope) ? scope.GetString() ?? "" : "",
        };
    }

    private async Task<Uri> GetSsoBaseAsync(CancellationToken cancellationToken)
    {
        if (_ssoBase is not null)
        {
            return _ssoBase;
        }

        if (!string.IsNullOrWhiteSpace(_config.SsoUrlOverride))
        {
            _ssoBase = new Uri(_config.SsoUrlOverride.TrimEnd('/') + "/");
            _allowList.EnsureAllowed(_ssoBase);
            return _ssoBase;
        }

        var discover = new Uri(_config.EnvironmentUri, "/platform/oauth2/authorization/dynatrace-sso");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, discover);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
            {
                var target = location.IsAbsoluteUri ? location : new Uri(discover, location);
                _allowList.EnsureAllowed(target);
                _ssoBase = new Uri(target.GetLeftPart(UriPartial.Authority) + "/");
                return _ssoBase;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Falha ao descobrir SSO Dynatrace: " + ex.Message);
        }

        _ssoBase = new Uri("https://sso.dynatrace.com/");
        return _ssoBase;
    }

    private void Store(CachedToken token, IReadOnlyList<string> scopes)
    {
        token.Scope = string.Join(' ', scopes);
        _cache.Write(token);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Dictionary<string, string> ParseQuery(Uri uri)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var raw = uri.Query.TrimStart('?');
        if (string.IsNullOrEmpty(raw))
        {
            return map;
        }

        foreach (var part in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            var key = Uri.UnescapeDataString(pair[0]);
            var value = pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace("+", "%20")) : string.Empty;
            map[key] = value;
        }

        return map;
    }

    private static int GetFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
