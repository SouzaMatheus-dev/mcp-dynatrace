using System.Globalization;
using System.Text.RegularExpressions;

namespace McpDynatrace.Dql;

internal static partial class DqlText
{
    public static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public static string Window(string? from) => string.IsNullOrWhiteSpace(from) ? "-1h" : from.Trim();

    public static string FromClause(string? from, string? to = null)
    {
        var start = FormatInstant(from, "-1h");
        if (string.IsNullOrWhiteSpace(to))
        {
            return "from:" + start;
        }

        return "from:" + start + ", to:" + FormatInstant(to, "now()");
    }

    public static string FormatInstant(string? value, string fallback)
    {
        var raw = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        if (raw.Equals("now", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("now()", StringComparison.OrdinalIgnoreCase))
        {
            return "now()";
        }

        if (RelativeNow().Match(raw) is { Success: true } relative)
        {
            return "now()" + relative.Groups[1].Value;
        }

        if (RelativeBare().Match(raw) is { Success: true } bare)
        {
            return "now()" + bare.Groups[1].Value;
        }

        if (raw.StartsWith("now()", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch))
        {
            var timestamp = epoch > 10_000_000_000
                ? DateTimeOffset.FromUnixTimeMilliseconds(epoch)
                : DateTimeOffset.FromUnixTimeSeconds(epoch);
            return "timestamp(\"" + timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "\")";
        }

        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
        {
            return "timestamp(\"" + parsed.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "\")";
        }

        return "now()" + (fallback.StartsWith('-') ? fallback : "-1h");
    }

    public static string ServiceFilter(string? service)
    {
        if (string.IsNullOrWhiteSpace(service))
        {
            return string.Empty;
        }

        var value = Escape(service.Trim());
        return $"""
            | filter contains(service.name, "{value}") or contains(endpoint.name, "{value}") or contains(dt.entity.service, "{value}")
            """;
    }

    public static string TraceFilter(string? traceId)
    {
        if (string.IsNullOrWhiteSpace(traceId))
        {
            return string.Empty;
        }

        return $"""| filter trace.id == "{Escape(traceId.Trim())}" """;
    }

    [GeneratedRegex(@"^now\(\)\s*([+-]\d+[smhdw])$", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeNow();

    [GeneratedRegex(@"^(?:now)?([+-]\d+[smhdw])$", RegexOptions.IgnoreCase)]
    private static partial Regex RelativeBare();
}
