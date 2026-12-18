using System.Text.RegularExpressions;

namespace McpDynatrace.Services;

public static partial class SecretRedactor
{
    public static string Redact(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value ?? string.Empty;
        }

        var redacted = BearerRegex().Replace(value, "Authorization: Bearer [REDACTED]");
        redacted = ApiTokenRegex().Replace(redacted, "Api-Token [REDACTED]");
        redacted = SecretRegex().Replace(redacted, "$1[REDACTED]");
        return redacted;
    }

    [GeneratedRegex(@"Authorization:\s*Bearer\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"Api-Token\s+\S+", RegexOptions.IgnoreCase)]
    private static partial Regex ApiTokenRegex();

    [GeneratedRegex(@"(token|secret|password|apikey)\s*[:=]\s*\S+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretRegex();
}
