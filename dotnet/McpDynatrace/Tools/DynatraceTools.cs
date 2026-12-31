using System.ComponentModel;
using System.Text.Json;
using McpDynatrace.Dql;
using McpDynatrace.Services;
using ModelContextProtocol.Server;

namespace McpDynatrace.Tools;

[McpServerToolType]
public sealed class DynatraceTools
{
    private readonly DynatraceClient _client;
    private readonly MutationGuard _writes;
    private readonly GrailBudget _budget;
    private readonly GrailQueryService _grail;

    public DynatraceTools(DynatraceClient client, MutationGuard writes, GrailBudget budget, GrailQueryService grail)
    {
        _client = client;
        _writes = writes;
        _budget = budget;
        _grail = grail;
    }

    [McpServerTool(Name = "get_environment_info"), Description("Informações do ambiente Dynatrace autenticado.")]
    public async Task<string> GetEnvironmentInfo()
    {
        var auth = AuthSnapshot();
        if (_client.Config.IsPlatform)
        {
            try
            {
                var metadata = await _client.PlatformGetAsync("/platform/metadata/v1/environment");
                return JsonUtil.Serialize(new
                {
                    environment = _client.Config.EnvironmentUri.ToString(),
                    classicApi = _client.Config.ClassicApiUri.ToString(),
                    edition = _client.Config.Edition.ToString(),
                    auth = auth.Mode,
                    grailReady = true,
                    tokenConfigured = auth.TokenConfigured,
                    warning = auth.Warning,
                    metadata = JsonSerializer.Deserialize<object>(metadata),
                });
            }
            catch (Exception ex)
            {
                return JsonUtil.Serialize(new
                {
                    environment = _client.Config.EnvironmentUri.ToString(),
                    classicApi = _client.Config.ClassicApiUri.ToString(),
                    edition = _client.Config.Edition.ToString(),
                    auth = auth.Mode,
                    grailReady = false,
                    tokenConfigured = auth.TokenConfigured,
                    warning = string.Join(" ", new[] { auth.Warning, ex.Message }.Where(v => !string.IsNullOrWhiteSpace(v))),
                });
            }
        }

        return JsonUtil.Serialize(new
        {
            environment = _client.Config.EnvironmentUri.ToString(),
            classicApi = _client.Config.ClassicApiUri.ToString(),
            edition = "ManagedClassic",
            auth = auth.Mode,
            grailReady = false,
            tokenConfigured = auth.TokenConfigured,
            warning = auth.Warning,
        });
    }

    [McpServerTool(Name = "find_entity_by_name"), Description("Busca entidades monitoradas pelo nome.")]
    public async Task<string> FindEntityByName(string name, string? entitySelector = null)
    {
        var selector = entitySelector ?? $"entityName.contains(\"{Escape(name)}\")";
        try
        {
            return await _client.EnvGetAsync("/api/v2/entities", new Dictionary<string, string?>
            {
                ["entitySelector"] = selector,
                ["pageSize"] = "50",
                ["from"] = "now-24h",
            });
        }
        catch (Exception ex) when (_client.Config.IsPlatform && IsFallbackStatus(ex))
        {
            return await ExecuteDql(InvestigationQueries.FindEntities(name));
        }
    }

    [McpServerTool(Name = "get_problem_details"), Description("Obtém detalhes de um problema Davis pelo ID (P-123 ou problemId).")]
    public Task<string> GetProblemDetails(string problemId) =>
        _client.EnvGetAsync($"/api/v2/problems/{Uri.EscapeDataString(problemId)}");

    [McpServerTool(Name = "get_entity_by_id"), Description("Obtém uma entidade Smartscape/Environment pelo ID (SERVICE-xxx, HOST-xxx).")]
    public Task<string> GetEntityById(string entityId) =>
        _client.EnvGetAsync($"/api/v2/entities/{Uri.EscapeDataString(entityId)}");

    [McpServerTool(Name = "search_documents"), Description("Busca dashboards e notebooks da Platform pelo título.")]
    public Task<string> SearchDocuments(string? query = null, int? pageSize = 20)
    {
        _client.EnsurePlatform("search_documents");
        var filter = string.IsNullOrWhiteSpace(query) ? null : $"contains(name,'{Escape(query)}')";
        return _client.PlatformGetAsync("/platform/document/v1/documents", new Dictionary<string, string?>
        {
            ["filter"] = filter,
            ["page-size"] = (pageSize ?? 20).ToString(),
        });
    }

    [McpServerTool(Name = "fetch_logs"), Description("Atalho DQL: busca logs no Grail sem escrever a consulta.")]
    public Task<string> FetchLogs(string? query = null, string? from = "-2h", string? to = null, int? limit = 50, string? dql = null)
    {
        _client.EnsurePlatform("fetch_logs");
        if (!string.IsNullOrWhiteSpace(dql))
        {
            return ExecuteDql(dql);
        }

        var filter = string.IsNullOrWhiteSpace(query)
            ? "| filter isNotNull(content) or isNotNull(MessageTemplate)"
            : $"""| filter contains(coalesce(content, MessageTemplate), "{Escape(query)}")""";
        var built = $"""
            fetch logs, {Dql.DqlText.FromClause(from ?? "-2h", to)}
            {filter}
            | fieldsAdd texto = coalesce(content, MessageTemplate)
            | sort timestamp desc
            | limit {limit ?? 50}
            """;
        return ExecuteDql(built);
    }

    [McpServerTool(Name = "fetch_metrics"), Description("Consulta métrica (Grail timeseries no SaaS, Metrics API v2 no Classic).")]
    public Task<string> FetchMetrics(string metric, string? from = "now-2h", string? entitySelector = null)
    {
        if (_client.Config.IsPlatform)
        {
            var dql = $"""
                timeseries avg({metric}), {Dql.DqlText.FromClause(from ?? "now-2h")}
                """;
            return ExecuteDql(dql);
        }

        return _client.EnvGetAsync("/api/v2/metrics/query", new Dictionary<string, string?>
        {
            ["metricSelector"] = metric,
            ["from"] = from,
            ["entitySelector"] = entitySelector,
        });
    }

    [McpServerTool(Name = "extract_log_patterns"), Description("Agrupa linhas de log parecidas (count por content) a partir de um DQL ou dos logs recentes.")]
    public Task<string> ExtractLogPatterns(string? dql = null, string? from = "-2h", int? limit = 50)
    {
        _client.EnsurePlatform("extract_log_patterns");
        var summarize = "| summarize count = count(), by:{coalesce(content, MessageTemplate)}";
        var query = string.IsNullOrWhiteSpace(dql)
            ? $"""
                fetch logs, {Dql.DqlText.FromClause(from ?? "-2h")}
                | filter isNotNull(content) or isNotNull(MessageTemplate)
                {summarize}
                | sort count desc
                | limit {limit ?? 50}
                """
            : $"""
                {dql}
                {summarize}
                | sort count desc
                | limit {limit ?? 50}
                """;
        return ExecuteDql(query);
    }

    [McpServerTool(Name = "investigate_problem"), Description("Abre um problema: detalhes + entidades afetadas + logs recentes (SaaS).")]
    public async Task<string> InvestigateProblem(string problemId, string? from = "-2h", int? logLimit = 40)
    {
        var details = await GetProblemDetails(problemId);
        object? logs = null;
        string? logsError = null;
        var entityIds = new List<string>();
        using (var doc = JsonDocument.Parse(details))
        {
            CollectEntityIds(doc.RootElement, entityIds);
        }

        if (_client.Config.IsPlatform)
        {
            try
            {
                var filter = entityIds.Count == 0
                    ? $"""| filter contains(content, "{Escape(problemId)}")"""
                    : "| filter " + string.Join(" or ", entityIds.Take(5).Select(id => $"""matchesValue(dt.entity.service, "{Escape(id)}") or matchesPhrase(content, "{Escape(id)}")"""));
                var dql = $"""
                    fetch logs, {Dql.DqlText.FromClause(from ?? "-2h")}
                    {filter}
                    | sort timestamp desc
                    | limit {logLimit ?? 40}
                    """;
                logs = JsonSerializer.Deserialize<object>(await ExecuteDql(dql));
            }
            catch (Exception ex)
            {
                logsError = ex.Message;
            }
        }

        return JsonUtil.Serialize(new
        {
            problemId,
            entityIds,
            problem = JsonSerializer.Deserialize<object>(details),
            logs,
            logsError,
        });
    }

    [McpServerTool(Name = "list_problems"), Description("Lista problemas Davis (Environment API v2).")]
    public async Task<string> ListProblems(string? from = "now-24h", string? to = "now", int? pageSize = 20, string? problemSelector = null)
    {
        try
        {
            return await _client.EnvGetAsync("/api/v2/problems", new Dictionary<string, string?>
            {
                ["from"] = from,
                ["to"] = to,
                ["pageSize"] = (pageSize ?? 20).ToString(),
                ["problemSelector"] = problemSelector,
            });
        }
        catch (Exception ex) when (_client.Config.IsPlatform && IsFallbackStatus(ex))
        {
            return await ExecuteDql(InvestigationQueries.DavisProblems(from));
        }
    }

    [McpServerTool(Name = "list_vulnerabilities"), Description("Lista vulnerabilidades (securityProblems).")]
    public Task<string> ListVulnerabilities(string? from = "now-30d", int? pageSize = 20, string? securityProblemSelector = null) =>
        _client.EnvGetAsync("/api/v2/securityProblems", new Dictionary<string, string?>
        {
            ["from"] = from,
            ["pageSize"] = (pageSize ?? 20).ToString(),
            ["securityProblemSelector"] = securityProblemSelector,
        });

    [McpServerTool(Name = "get_kubernetes_events"), Description("Lista eventos Kubernetes ou de um cluster.")]
    public Task<string> GetKubernetesEvents(string? clusterId = null, string? from = "now-2h", int? pageSize = 50)
    {
        var selector = string.IsNullOrWhiteSpace(clusterId)
            ? "eventType(\"KUBERNETES_\")"
            : $"eventType(\"KUBERNETES_\"),entityId(\"{clusterId}\")";
        return _client.EnvGetAsync("/api/v2/events", new Dictionary<string, string?>
        {
            ["from"] = from,
            ["pageSize"] = (pageSize ?? 50).ToString(),
            ["eventSelector"] = selector,
        });
    }

    [McpServerTool(Name = "verify_dql"), Description("Valida a sintaxe de uma consulta DQL.")]
    public Task<string> VerifyDql(string dql) => _grail.VerifyAsync(dql);

    [McpServerTool(Name = "execute_dql"), Description("Executa DQL no Grail (poll até concluir). Respeita DT_GRAIL_QUERY_BUDGET_GB.")]
    public Task<string> ExecuteDql(string dql, int? maxResultRecords = null, int? maxResultBytes = null) =>
        _grail.ExecuteAsync(dql, maxResultRecords, maxResultBytes);

    [McpServerTool(Name = "generate_dql_from_natural_language"), Description("Gera DQL a partir de linguagem natural (Davis Copilot).")]
    public Task<string> GenerateDqlFromNaturalLanguage(string text)
    {
        _client.EnsurePlatform("generate_dql_from_natural_language");
        return _client.PlatformPostAsync("/platform/davis-copilot/v1/skills/nl2dql:generate", new { text });
    }

    [McpServerTool(Name = "explain_dql_in_natural_language"), Description("Explica uma consulta DQL em linguagem natural.")]
    public Task<string> ExplainDqlInNaturalLanguage(string dql)
    {
        _client.EnsurePlatform("explain_dql_in_natural_language");
        return _client.PlatformPostAsync("/platform/davis-copilot/v1/skills/dql2nl:explain", new { dql });
    }

    [McpServerTool(Name = "chat_with_davis_copilot"), Description("Conversa com o Davis Copilot.")]
    public Task<string> ChatWithDavisCopilot(string text, string? context = null)
    {
        _client.EnsurePlatform("chat_with_davis_copilot");
        return _client.PlatformPostAsync("/platform/davis-copilot/v1/skills/conversation:prompt", new
        {
            text,
            context = string.IsNullOrWhiteSpace(context) ? null : JsonSerializer.Deserialize<object>(context),
        });
    }

    [McpServerTool(Name = "list_davis_analyzers"), Description("Lista Davis Analyzers disponíveis.")]
    public Task<string> ListDavisAnalyzers()
    {
        _client.EnsurePlatform("list_davis_analyzers");
        return _client.PlatformGetAsync("/platform/davis/analyzers/v1/analyzers");
    }

    [McpServerTool(Name = "execute_davis_analyzer"), Description("Executa um Davis Analyzer pelo ID.")]
    public Task<string> ExecuteDavisAnalyzer(string analyzerId, string? body = null)
    {
        _client.EnsurePlatform("execute_davis_analyzer");
        object payload = string.IsNullOrWhiteSpace(body) ? new { } : JsonSerializer.Deserialize<object>(body)!;
        return _client.PlatformPostAsync($"/platform/davis/analyzers/v1/analyzers/{Uri.EscapeDataString(analyzerId)}:execute", payload);
    }

    [McpServerTool(Name = "list_exceptions"), Description("Lista exceções via DQL em spans.")]
    public Task<string> ListExceptions(string? from = "-2h", int? limit = 50)
    {
        _client.EnsurePlatform("list_exceptions");
        var dql = $"""
            fetch spans, {Dql.DqlText.FromClause(from ?? "-2h")}
            | filter isNotNull(span.events)
            | filter span.events[][span_event.name] == "exception"
            | fields timestamp, span.id, trace.id, k8s.cluster.name, k8s.namespace.name, exception.type = span.events[][exception.type], exception.message = span.events[][exception.message]
            | limit {limit ?? 50}
            """;
        return ExecuteDql(dql);
    }

    [McpServerTool(Name = "reset_grail_budget"), Description("Zera o contador de orçamento Grail da sessão MCP.")]
    public string ResetGrailBudget()
    {
        _client.EnsurePlatform("reset_grail_budget");
        _budget.Reset();
        return JsonUtil.Serialize(new { ok = true, budget = _budget.Snapshot() });
    }

    [McpServerTool(Name = "create_dynatrace_notebook"), Description("Cria um notebook. content JSON: [{type,text}]. Requer DT_ENABLE_WRITES=true e confirm=true.")]
    public Task<string> CreateDynatraceNotebook(string name, string content, bool confirm = false, string? description = null)
    {
        _client.EnsurePlatform("create_dynatrace_notebook");
        _writes.EnsureAllowed("create_dynatrace_notebook", confirm);
        using var items = JsonDocument.Parse(content);
        var sections = new List<object>();
        foreach (var item in items.RootElement.EnumerateArray())
        {
            var type = item.GetProperty("type").GetString();
            var text = item.GetProperty("text").GetString();
            if (string.Equals(type, "dql", StringComparison.OrdinalIgnoreCase))
            {
                sections.Add(new
                {
                    id = Guid.NewGuid().ToString(),
                    type = "dql",
                    showTitle = false,
                    state = new { input = new { value = text } },
                });
            }
            else
            {
                sections.Add(new { id = Guid.NewGuid().ToString(), type = "markdown", markdown = text });
            }
        }

        var notebook = JsonUtil.Serialize(new { version = "7", sections });
        return _client.PlatformPostAsync("/platform/document/v1/documents", new
        {
            name,
            description = description ?? "",
            type = "notebook",
            content = notebook,
        });
    }

    [McpServerTool(Name = "send_email"), Description("Envia e-mail via API de e-mail da Platform. Requer DT_ENABLE_WRITES=true e confirm=true.")]
    public Task<string> SendEmail(string to, string subject, string body, bool confirm = false, string? cc = null, string? bcc = null)
    {
        _client.EnsurePlatform("send_email");
        _writes.EnsureAllowed("send_email", confirm);
        var toList = SplitEmails(to);
        var ccList = SplitEmails(cc);
        var bccList = SplitEmails(bcc);
        if (toList.Count + ccList.Count + bccList.Count > 10)
        {
            throw new InvalidOperationException("Máximo de 10 destinatários no total.");
        }

        return _client.PlatformPostAsync("/platform/email/v1/emails", new
        {
            toRecipients = new { emailAddresses = toList },
            ccRecipients = ccList.Count == 0 ? null : new { emailAddresses = ccList },
            bccRecipients = bccList.Count == 0 ? null : new { emailAddresses = bccList },
            subject,
            body = new { contentType = "text/plain", body },
        });
    }

    [McpServerTool(Name = "send_event"), Description("Ingere um evento na Environment API. Requer DT_ENABLE_WRITES=true e confirm=true.")]
    public Task<string> SendEvent(string title, string? properties = null, string? eventType = "CUSTOM_INFO", bool confirm = false)
    {
        _writes.EnsureAllowed("send_event", confirm);
        object props = string.IsNullOrWhiteSpace(properties) ? new Dictionary<string, string>() : JsonSerializer.Deserialize<object>(properties)!;
        return _client.EnvPostAsync("/api/v2/events/ingest", new
        {
            eventType,
            title,
            properties = props,
        });
    }

    [McpServerTool(Name = "send_slack_message"), Description("Envia mensagem Slack via conector da Platform. Requer DT_ENABLE_WRITES=true e confirm=true.")]
    public Task<string> SendSlackMessage(string channel, string message, bool confirm = false, string? connectionId = null)
    {
        _client.EnsurePlatform("send_slack_message");
        _writes.EnsureAllowed("send_slack_message", confirm);
        var id = connectionId ?? _client.Config.SlackConnectionId;
        return _client.PlatformPostAsync($"/platform/app-engine/app-functions/v1/apps/dynatrace.slack/functions/send-message", new
        {
            connectionId = id,
            channel,
            message,
        });
    }

    private static void CollectEntityIds(JsonElement root, List<string> ids)
    {
        foreach (var name in new[] { "affectedEntities", "impactedEntities", "affectedEntityIds" })
        {
            if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        ids.Add(value);
                    }

                    continue;
                }

                if (item.TryGetProperty("entityId", out var entityId))
                {
                    var id = entityId.ValueKind == JsonValueKind.Object && entityId.TryGetProperty("id", out var inner)
                        ? inner.GetString()
                        : entityId.GetString();
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ids.Add(id);
                    }
                }
            }
        }
    }

    private static List<string> SplitEmails(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static bool IsFallbackStatus(Exception ex) =>
        ex.Message.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("HTTP 404", StringComparison.OrdinalIgnoreCase);

    private (string Mode, bool TokenConfigured, string? Warning) AuthSnapshot()
    {
        var mode = _client.Config.ResolveAuthMode().ToString();
        var tokenConfigured = !string.IsNullOrWhiteSpace(_client.Config.ApiToken)
            || !string.IsNullOrWhiteSpace(_client.Config.PlatformToken);
        string? warning = null;
        if (_client.Config.IsPlatform && !string.IsNullOrWhiteSpace(_client.Config.ApiToken)
            && _client.Config.ResolveAuthMode() != DynatraceAuthMode.ApiToken)
        {
            warning = "DT_API_TOKEN está definido, mas o SaaS autentica por SSO. Token clássico sem leitura de bucket não consulta o Grail. Remova DT_API_TOKEN para usar o SSO com as permissões da sessão.";
        }
        else if (_client.Config.IsPlatform && _client.Config.ResolveAuthMode() == DynatraceAuthMode.ApiToken)
        {
            warning = "O SaaS está usando DT_API_TOKEN. Se o Grail responder sem permissão de bucket, remova essa variável e autentique pelo SSO.";
        }

        return (mode, tokenConfigured, warning);
    }
}
