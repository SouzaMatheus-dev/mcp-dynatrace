using System.Text.Json;
using McpDynatrace.Services;

namespace McpDynatrace.Investigation;

internal static class Diagnosis
{
    public const string Principle = "Ausência de evidência de falha não é evidência de saúde.";

    public static string Build(
        string tool,
        string verdict,
        string confidence,
        string summary,
        string? service,
        string? from,
        IEnumerable<QueryOutcome> queries,
        IEnumerable<string>? findings = null,
        IEnumerable<string>? discarded = null,
        IEnumerable<string>? actions = null,
        IEnumerable<string>? limitations = null,
        bool includeQueries = false,
        bool includeRecords = true,
        IEnumerable<object>? topFindings = null)
    {
        var queryList = queries.ToList();
        var limits = (limitations ?? []).ToList();
        var permissionDenied = queryList.Any(q =>
            (q.Error?.Contains("MISSING_BUCKET_PERMISSIONS", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (q.Json?.Contains("MISSING_BUCKET_PERMISSIONS", StringComparison.OrdinalIgnoreCase) ?? false) ||
            (q.Error?.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase) ?? false));
        foreach (var failed in queryList.Where(q => !q.Success))
        {
            limits.Add($"Consulta '{failed.Name}' falhou: {failed.Error}");
        }

        if (permissionDenied)
        {
            verdict = "INCONCLUSIVE";
            confidence = "low";
            limits.Add("Permissão negada em bucket ou API. Ausência de spans não prova saúde.");
        }

        var spans = queryList.Select(q => ReadLong(q.Json, "spans")).DefaultIfEmpty(0).Max();
        if (verdict is "OBSERVED_OK" && (queryList.All(q => !q.Success || q.RecordCount == 0) || (spans == 0 && queryList.Any(q => q.Json?.Contains("\"spans\"", StringComparison.Ordinal) == true))))
        {
            verdict = "INCONCLUSIVE";
            confidence = "low";
            summary = "Não há evidência suficiente para afirmar saúde. " + summary;
        }

        return JsonUtil.Serialize(new
        {
            tool,
            verdict,
            confidence,
            principle = Principle,
            summary,
            service,
            period = Dql.DqlText.Window(from),
            findings = findings ?? [],
            topFindings = topFindings ?? [],
            discardedHypotheses = discarded ?? [],
            recommendedActions = actions ?? [],
            limitations = limits.Distinct().ToArray(),
            permissionDenied,
            blindSpots = permissionDenied
                ? new[] { "Bucket ou escopo sem leitura. Trate o resultado como ponto cego." }
                : Array.Empty<string>(),
            dataSource = "grail",
            queries = queryList.Select(q => new
            {
                q.Name,
                Dql = includeQueries ? q.Dql : null,
                q.Success,
                q.RecordCount,
                q.Error,
                records = includeRecords ? ExtractRecords(q.Json) : null,
            }),
        });
    }

    public static string CoverageVerdict(QueryOutcome coverage)
    {
        if (!coverage.Success)
        {
            return "INCONCLUSIVE";
        }

        return coverage.RecordCount == 0 || ReadLong(coverage.Json, "spans") == 0
            ? "INCONCLUSIVE"
            : "OBSERVED_OK";
    }

    public static IReadOnlyList<object> CompactRecords(string? json, int limit = 5)
    {
        var items = new List<object>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return items;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("records", out var records) || records.ValueKind != JsonValueKind.Array)
            {
                return items;
            }

            foreach (var record in records.EnumerateArray().Take(limit))
            {
                items.Add(new
                {
                    service = ReadText(record, "service.name"),
                    dependency = FirstText(record, "server.address", "endpoint.name", "db.system", "messaging.system"),
                    status = FirstText(record, "http.response.status_code"),
                    failures = ReadLong(record, "failures"),
                    onset = FirstText(record, "onset"),
                    lastSeen = FirstText(record, "lastSeen"),
                    sampleTrace = FirstText(record, "sampleTrace"),
                });
            }
        }
        catch (JsonException)
        {
            return items;
        }

        return items;
    }

    public static object CompactEnvelope(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return new
            {
                tool = ReadText(root, "tool"),
                verdict = ReadText(root, "verdict"),
                confidence = ReadText(root, "confidence"),
                summary = ReadText(root, "summary"),
                findings = root.TryGetProperty("findings", out var findings) ? JsonSerializer.Deserialize<object>(findings.GetRawText()) : null,
                limitations = root.TryGetProperty("limitations", out var limitations) ? JsonSerializer.Deserialize<object>(limitations.GetRawText()) : null,
                blindSpots = root.TryGetProperty("blindSpots", out var blind) ? JsonSerializer.Deserialize<object>(blind.GetRawText()) : null,
                topFindings = root.TryGetProperty("topFindings", out var top) ? JsonSerializer.Deserialize<object>(top.GetRawText()) : null,
            };
        }
        catch (JsonException)
        {
            return json;
        }
    }

    public static long ReadLong(string? json, string field)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return 0;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("records", out var records) || records.ValueKind != JsonValueKind.Array)
            {
                return 0;
            }

            foreach (var record in records.EnumerateArray())
            {
                if (TryGetNumber(record, field, out var value))
                {
                    return value;
                }
            }
        }
        catch (JsonException)
        {
            return 0;
        }

        return 0;
    }

    private static object? ExtractRecords(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("records", out var records))
            {
                return JsonSerializer.Deserialize<object>(records.GetRawText());
            }

            return JsonSerializer.Deserialize<object>(json);
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static string? FirstText(JsonElement record, params string[] fields)
    {
        foreach (var field in fields)
        {
            var value = ReadText(record, field);
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    private static string? ReadText(JsonElement record, string field)
    {
        if (!record.TryGetProperty(field, out var el) || el.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        return el.ValueKind == JsonValueKind.String ? el.GetString() : el.ToString();
    }

    private static long ReadLong(JsonElement record, string field) =>
        TryGetNumber(record, field, out var value) ? value : 0;

    private static bool TryGetNumber(JsonElement record, string field, out long value)
    {
        value = 0;
        if (!record.TryGetProperty(field, out var el))
        {
            return false;
        }

        if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out value))
        {
            return true;
        }

        return el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out value);
    }
}
