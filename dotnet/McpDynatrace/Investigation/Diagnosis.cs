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
        IEnumerable<string>? limitations = null)
    {
        var queryList = queries.ToList();
        var limits = (limitations ?? []).ToList();
        foreach (var failed in queryList.Where(q => !q.Success))
        {
            limits.Add($"Consulta '{failed.Name}' falhou: {failed.Error}");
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
            discardedHypotheses = discarded ?? [],
            recommendedActions = actions ?? [],
            limitations = limits.Distinct().ToArray(),
            queries = queryList.Select(q => new
            {
                q.Name,
                q.Dql,
                q.Success,
                q.RecordCount,
                q.Error,
                records = ExtractRecords(q.Json),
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
