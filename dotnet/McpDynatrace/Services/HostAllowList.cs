namespace McpDynatrace.Services;

public sealed class HostAllowList
{
    private readonly HashSet<string> _exact = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _suffixes =
    [
        ".apps.dynatrace.com",
        ".live.dynatrace.com",
        ".dynatrace.com",
        ".dynatracelabs.com",
        "sso.dynatrace.com",
    ];

    public HostAllowList(McpConfig config)
    {
        Add(config.EnvironmentUri.Host);
        if (config.ClassicEnvironmentUri is not null)
        {
            Add(config.ClassicEnvironmentUri.Host);
        }

        Add(config.ClassicApiUri.Host);
        foreach (var host in config.ExtraAllowedHosts)
        {
            Add(host);
        }
    }

    public void EnsureAllowed(Uri uri)
    {
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !(uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp))
        {
            throw new InvalidOperationException($"URL recusada: {uri.Scheme} não é permitido.");
        }

        if (uri.IsLoopback)
        {
            return;
        }

        if (_exact.Contains(uri.Host) || _suffixes.Any(s => uri.Host.Equals(s.TrimStart('.'), StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        throw new InvalidOperationException($"Host não autorizado: {uri.Host}.");
    }

    private void Add(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return;
        }

        var trimmed = host.Trim().TrimStart('*');
        if (trimmed.StartsWith('.'))
        {
            _suffixes.Add(trimmed);
            return;
        }

        _exact.Add(trimmed);
    }
}
