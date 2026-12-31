using System.Text.Json;

namespace McpDynatrace.Services;

public sealed class GrailQueryService
{
    private readonly DynatraceClient _client;
    private readonly GrailBudget _budget;

    public GrailQueryService(DynatraceClient client, GrailBudget budget)
    {
        _client = client;
        _budget = budget;
    }

    public Task<string> VerifyAsync(string dql)
    {
        _client.EnsurePlatform("verify_dql");
        return _client.PlatformPostAsync("/platform/storage/query/v1/query:verify", new { query = dql });
    }

    public async Task<string> ExecuteAsync(string dql, int? maxResultRecords = null, int? maxResultBytes = null)
    {
        _client.EnsurePlatform("execute_dql");
        _budget.EnsureAvailable();
        var body = new
        {
            query = dql,
            maxResultRecords = maxResultRecords ?? _client.Config.MaxResultRecords,
            maxResultBytes = maxResultBytes ?? _client.Config.MaxResultBytes,
            requestTimeoutMilliseconds = Math.Max(1000, (_client.Config.TimeoutSeconds - 5) * 1000),
        };
        var started = await _client.PlatformPostAsync("/platform/storage/query/v1/query:execute", body);
        using var doc = JsonDocument.Parse(started);
        if (doc.RootElement.TryGetProperty("result", out var immediate))
        {
            return WrapDql(immediate);
        }

        if (!doc.RootElement.TryGetProperty("requestToken", out var tokenEl))
        {
            return started;
        }

        var token = tokenEl.GetString();
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(2000);
            var polled = await _client.PlatformGetAsync("/platform/storage/query/v1/query:poll", new Dictionary<string, string?>
            {
                ["request-token"] = token,
            });
            using var poll = JsonDocument.Parse(polled);
            if (poll.RootElement.TryGetProperty("result", out var result))
            {
                return WrapDql(result);
            }

            var state = poll.RootElement.TryGetProperty("state", out var st) ? st.GetString() : "";
            if (!string.Equals(state, "RUNNING", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(state, "NOT_STARTED", StringComparison.OrdinalIgnoreCase))
            {
                return polled;
            }
        }

        try
        {
            await _client.PlatformPostAsync("/platform/storage/query/v1/query:cancel", new { requestToken = token });
        }
        catch
        {
            // best effort
        }

        throw new TimeoutException("A consulta DQL excedeu o tempo de espera e foi cancelada.");
    }

    public async Task<QueryOutcome> TryExecuteAsync(string name, string dql, int? maxResultRecords = null)
    {
        try
        {
            var json = await ExecuteAsync(dql, maxResultRecords);
            return QueryOutcome.Ok(name, dql, json);
        }
        catch (Exception ex)
        {
            return QueryOutcome.Fail(name, dql, ex.Message);
        }
    }

    private string WrapDql(JsonElement result)
    {
        long scanned = 0;
        if (result.TryGetProperty("metadata", out var meta)
            && meta.TryGetProperty("grail", out var grail)
            && grail.TryGetProperty("scannedBytes", out var bytes)
            && bytes.TryGetInt64(out scanned))
        {
            var warning = _budget.Add(scanned);
            if (!string.IsNullOrEmpty(warning))
            {
                var payload = GrailPayload.Thin(AnnotateNotifications(result)).TrimEnd();
                if (payload.EndsWith('}'))
                {
                    return payload[..^1] + $",\"budgetWarning\":{JsonUtil.Serialize(warning)},\"budget\":{JsonUtil.Serialize(_budget.Snapshot())}}}";
                }
            }
        }

        return GrailPayload.Thin(AnnotateNotifications(result));
    }

    internal static string AnnotateNotifications(JsonElement result)
    {
        var raw = result.GetRawText();
        if (!raw.Contains("MISSING_BUCKET_PERMISSIONS", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        var denied = true;
        var payload = raw.TrimEnd();
        if (!payload.EndsWith('}'))
        {
            return raw;
        }

        return payload[..^1] +
               ",\"permissionDenied\":" + (denied ? "true" : "false") +
               ",\"blindSpots\":[\"Bucket Grail sem permissão de leitura; ausência de spans/logs não prova saúde.\"]" +
               ",\"dataSource\":\"grail\"" +
               ",\"verdict\":\"INCONCLUSIVE\"" +
               ",\"confidence\":\"low\"}";
    }
}

public sealed class QueryOutcome
{
    public required string Name { get; init; }
    public required string Dql { get; init; }
    public string? Json { get; init; }
    public string? Error { get; init; }
    public bool Success => Error is null;
    public int RecordCount { get; init; }

    public static QueryOutcome Ok(string name, string dql, string json) => new()
    {
        Name = name,
        Dql = dql,
        Json = json,
        RecordCount = CountRecords(json),
    };

    public static QueryOutcome Fail(string name, string dql, string error) => new()
    {
        Name = name,
        Dql = dql,
        Error = error,
    };

    public static int CountRecords(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("records", out var records) && records.ValueKind == JsonValueKind.Array)
            {
                return records.GetArrayLength();
            }
        }
        catch (JsonException)
        {
            return 0;
        }

        return 0;
    }
}
