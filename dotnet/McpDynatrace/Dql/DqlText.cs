namespace McpDynatrace.Dql;

internal static class DqlText
{
    public static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public static string Window(string? from) => string.IsNullOrWhiteSpace(from) ? "-1h" : from.Trim();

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
}
