namespace McpDynatrace.Services;

public enum DynatraceEdition
{
    SaasPlatform,
    ManagedClassic,
}

public enum DynatraceAuthMode
{
    Auto,
    OAuthInteractive,
    OAuthClientCredentials,
    PlatformToken,
    ApiToken,
}

public sealed class McpConfig
{
    public const string DefaultPublicClientId = "dt0s12.local-dt-mcp-server";

    public Uri EnvironmentUri { get; }
    public Uri? ClassicEnvironmentUri { get; }
    public DynatraceEdition Edition { get; }
    public DynatraceAuthMode AuthMode { get; }
    public string? OAuthClientId { get; }
    public string? OAuthClientSecret { get; }
    public string? PlatformToken { get; }
    public string? ApiToken { get; }
    public string? SsoUrlOverride { get; }
    public string SlackConnectionId { get; }
    public double GrailBudgetGb { get; }
    public bool EnableWrites { get; }
    public int TimeoutSeconds { get; }
    public int MaxResponseBytes { get; }
    public int MaxResultRecords { get; }
    public int MaxResultBytes { get; }
    public IReadOnlyList<string> ExtraAllowedHosts { get; }

    public McpConfig()
        : this(Environment.GetEnvironmentVariable)
    {
    }

    public McpConfig(Func<string, string?> env)
    {
        var environment = Required(env, "DT_ENVIRONMENT");
        EnvironmentUri = ParseHttps(environment, "DT_ENVIRONMENT");
        ClassicEnvironmentUri = OptionalHttps(env, "DT_CLASSIC_ENVIRONMENT");
        OAuthClientId = First(env, "DT_OAUTH_CLIENT_ID", "OAUTH_CLIENT_ID");
        OAuthClientSecret = First(env, "DT_OAUTH_CLIENT_SECRET", "OAUTH_CLIENT_SECRET");
        PlatformToken = First(env, "DT_PLATFORM_TOKEN");
        ApiToken = First(env, "DT_API_TOKEN", "DT_API_TOKEN_SECRET");
        SsoUrlOverride = First(env, "DT_SSO_URL");
        SlackConnectionId = First(env, "SLACK_CONNECTION_ID") ?? "fake-slack-connection-id";
        GrailBudgetGb = GetDouble(env, "DT_GRAIL_QUERY_BUDGET_GB", 1000);
        EnableWrites = GetBool(env, "DT_ENABLE_WRITES", false);
        TimeoutSeconds = GetInt(env, "DT_TIMEOUT_SECONDS", 60);
        MaxResponseBytes = GetInt(env, "DT_MAX_RESPONSE_BYTES", 4 * 1024 * 1024);
        MaxResultRecords = GetInt(env, "DT_MAX_RESULT_RECORDS", 1000);
        MaxResultBytes = GetInt(env, "DT_MAX_RESULT_BYTES", 4 * 1024 * 1024);
        ExtraAllowedHosts = Split(First(env, "DT_ALLOW_HOSTS"));
        AuthMode = ParseAuth(First(env, "DT_AUTH_MODE") ?? "auto");
        Edition = DetectEdition(EnvironmentUri, First(env, "DT_EDITION"));
    }

    public bool IsPlatform => Edition == DynatraceEdition.SaasPlatform;

    public Uri ClassicApiUri => RewriteAppsToLive(ClassicEnvironmentUri ?? EnvironmentUri);

    public Uri ResolveEndpointUri(string relativePath)
    {
        var path = relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        var baseUri = path.StartsWith("/api/v2/", StringComparison.OrdinalIgnoreCase)
            ? ClassicApiUri
            : EnvironmentUri;
        return new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/" + path.TrimStart('/'));
    }

    internal static Uri RewriteAppsToLive(Uri uri)
    {
        var host = uri.Host;
        if (host.EndsWith(".apps.dynatracelabs.com", StringComparison.OrdinalIgnoreCase))
        {
            host = host[..^".apps.dynatracelabs.com".Length] + ".live.dynatracelabs.com";
        }
        else if (host.EndsWith(".apps.dynatrace.com", StringComparison.OrdinalIgnoreCase))
        {
            host = host[..^".apps.dynatrace.com".Length] + ".live.dynatrace.com";
        }
        else
        {
            return uri;
        }

        var builder = new UriBuilder(uri) { Host = host };
        return builder.Uri;
    }

    internal DynatraceAuthMode ResolveAuthMode()
    {
        if (AuthMode != DynatraceAuthMode.Auto)
        {
            return AuthMode;
        }

        if (!string.IsNullOrWhiteSpace(PlatformToken))
        {
            return DynatraceAuthMode.PlatformToken;
        }

        if (!string.IsNullOrWhiteSpace(ApiToken) && !IsPlatform)
        {
            return DynatraceAuthMode.ApiToken;
        }

        if (!string.IsNullOrWhiteSpace(OAuthClientId) && !string.IsNullOrWhiteSpace(OAuthClientSecret))
        {
            return DynatraceAuthMode.OAuthClientCredentials;
        }

        if (!IsPlatform)
        {
            if (string.IsNullOrWhiteSpace(ApiToken))
            {
                throw new InvalidOperationException(
                    "Dynatrace Managed/Classic não oferece OAuth delegado de API. Defina DT_API_TOKEN.");
            }

            return DynatraceAuthMode.ApiToken;
        }

        return DynatraceAuthMode.OAuthInteractive;
    }

    public string EffectiveClientId =>
        string.IsNullOrWhiteSpace(OAuthClientId) ? DefaultPublicClientId : OAuthClientId;

    private static DynatraceEdition DetectEdition(Uri environment, string? overrideValue)
    {
        if (string.Equals(overrideValue, "managed", StringComparison.OrdinalIgnoreCase)
            || string.Equals(overrideValue, "classic", StringComparison.OrdinalIgnoreCase))
        {
            return DynatraceEdition.ManagedClassic;
        }

        if (environment.Host.Contains(".apps.dynatrace", StringComparison.OrdinalIgnoreCase)
            || environment.Host.Contains(".apps.dynatracelabs", StringComparison.OrdinalIgnoreCase))
        {
            return DynatraceEdition.SaasPlatform;
        }

        return DynatraceEdition.ManagedClassic;
    }

    private static DynatraceAuthMode ParseAuth(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "oauth" or "interactive" or "sso" => DynatraceAuthMode.OAuthInteractive,
            "client" or "clientcredentials" => DynatraceAuthMode.OAuthClientCredentials,
            "platform" or "platformtoken" => DynatraceAuthMode.PlatformToken,
            "api" or "token" or "apitoken" => DynatraceAuthMode.ApiToken,
            _ => DynatraceAuthMode.Auto,
        };

    private static Uri ParseHttps(string value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"{name} deve ser uma URL HTTPS (ex.: https://abc.apps.dynatrace.com).");
        }

        return uri;
    }

    private static Uri? OptionalHttps(Func<string, string?> env, string name)
    {
        var value = env(name);
        return string.IsNullOrWhiteSpace(value) ? null : ParseHttps(value, name);
    }

    private static string Required(Func<string, string?> env, string name)
    {
        var value = env(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Defina {name} com a URL do ambiente Dynatrace.");
        }

        return value.Trim().TrimEnd('/');
    }

    private static string? First(Func<string, string?> env, params string[] names)
    {
        foreach (var name in names)
        {
            var value = env(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static bool GetBool(Func<string, string?> env, string name, bool defaultValue)
    {
        var value = env(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
    }

    private static int GetInt(Func<string, string?> env, string name, int defaultValue) =>
        int.TryParse(env(name), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : defaultValue;

    private static double GetDouble(Func<string, string?> env, string name, double defaultValue) =>
        double.TryParse(env(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : defaultValue;

    private static IReadOnlyList<string> Split(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
