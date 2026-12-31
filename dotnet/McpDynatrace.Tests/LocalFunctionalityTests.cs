using System.Reflection;
using System.Runtime.ExceptionServices;
using McpDynatrace.Catalog;
using McpDynatrace.Resources;
using McpDynatrace.Services;
using McpDynatrace.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class LocalFunctionalityTests
{
    private static readonly Dictionary<string, string> PathFragments = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chat_with_davis_copilot"] = "/platform/davis-copilot/v1/skills/conversation:prompt",
        ["create_dynatrace_notebook"] = "/platform/document/v1/documents",
        ["execute_davis_analyzer"] = "/platform/davis/analyzers/v1/analyzers/",
        ["execute_dql"] = "/platform/storage/query/v1/query:execute",
        ["explain_dql_in_natural_language"] = "/platform/davis-copilot/v1/skills/dql2nl:explain",
        ["extract_log_patterns"] = "/platform/storage/query/v1/query:execute",
        ["fetch_logs"] = "/platform/storage/query/v1/query:execute",
        ["fetch_metrics"] = "/platform/storage/query/v1/query:execute",
        ["find_entity_by_name"] = "/api/v2/entities",
        ["generate_dql_from_natural_language"] = "/platform/davis-copilot/v1/skills/nl2dql:generate",
        ["get_entity_by_id"] = "/api/v2/entities/",
        ["get_environment_info"] = "/platform/metadata/v1/environment",
        ["get_kubernetes_events"] = "/api/v2/events",
        ["get_problem_details"] = "/api/v2/problems/",
        ["get_service_summary"] = "/platform/storage/query/v1/query:execute",
        ["investigate_problem"] = "/api/v2/problems/",
        ["list_davis_analyzers"] = "/platform/davis/analyzers/v1/analyzers",
        ["list_exceptions"] = "/platform/storage/query/v1/query:execute",
        ["list_problems"] = "/api/v2/problems",
        ["list_vulnerabilities"] = "/api/v2/securityProblems",
        ["search_documents"] = "/platform/document/v1/documents",
        ["send_email"] = "/platform/email/v1/emails",
        ["send_event"] = "/api/v2/events/ingest",
        ["send_slack_message"] = "/platform/app-engine/app-functions/v1/apps/dynatrace.slack/functions/send-message",
        ["verify_dql"] = "/platform/storage/query/v1/query:verify",
        ["analyze_business_outcomes"] = "/platform/storage/query/v1/query:execute",
        ["analyze_dependency_failures"] = "/platform/storage/query/v1/query:execute",
        ["analyze_database_performance"] = "/platform/storage/query/v1/query:execute",
        ["analyze_deployment_impact"] = "/platform/storage/query/v1/query:execute",
        ["analyze_distributed_trace"] = "/platform/storage/query/v1/query:execute",
        ["analyze_handled_exceptions"] = "/platform/storage/query/v1/query:execute",
        ["analyze_incident"] = "/platform/storage/query/v1/query:execute",
        ["analyze_infrastructure_health"] = "/platform/storage/query/v1/query:execute",
        ["analyze_messaging_health"] = "/platform/storage/query/v1/query:execute",
        ["analyze_retry_and_fallback"] = "/platform/storage/query/v1/query:execute",
        ["analyze_root_cause"] = "/api/v2/problems",
        ["analyze_runtime_health"] = "/platform/storage/query/v1/query:execute",
        ["analyze_service_dependencies"] = "/platform/storage/query/v1/query:execute",
        ["analyze_service_health"] = "/platform/storage/query/v1/query:execute",
        ["correlate_logs_metrics_traces"] = "/platform/storage/query/v1/query:execute",
        ["detect_observability_gaps"] = "/platform/storage/query/v1/query:execute",
        ["detect_performance_bottlenecks"] = "/platform/storage/query/v1/query:execute",
        ["detect_silent_failures"] = "/platform/storage/query/v1/query:execute",
        ["generate_incident_report"] = "/platform/storage/query/v1/query:execute",
    };

    public static TheoryData<string> AllTools()
    {
        var data = new TheoryData<string>();
        foreach (var name in ToolCatalog.Names)
        {
            data.Add(name);
        }

        return data;
    }

    [Fact]
    public void Suite_cobre_as_45_ferramentas() => Assert.Equal(45, ToolCatalog.All.Count);

    [Fact]
    public void Resource_dql_viewer_carrega_localmente()
    {
        var html = DqlResultsResource.Viewer();
        Assert.Contains("DQL Results Viewer", html, StringComparison.Ordinal);
        Assert.Contains("<html", html, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(AllTools))]
    public async Task Cada_ferramenta_executa_localmente_contra_http_simulado(string toolName)
    {
        var handler = new StubHandler { Response = SampleJson };
        var (instance, method) = Create(toolName, handler, enableWrites: true);
        var args = DummyArgs(method);

        var payload = await InvokeAsync(instance, method, args);

        Assert.False(string.IsNullOrWhiteSpace(payload), toolName);
        if (toolName is "reset_grail_budget")
        {
            Assert.Equal(0, handler.Calls);
            Assert.Contains("ok", payload, StringComparison.OrdinalIgnoreCase);
            return;
        }

        Assert.True(handler.Calls >= 1, $"{toolName} não chamou a API REST.");
        Assert.True(PathFragments.TryGetValue(toolName, out var fragment), $"Fragmento de URL ausente para {toolName}.");
        var urls = string.Join(" | ", handler.Requests.Select(r => r.Url));
        Assert.Contains(fragment, urls, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(AllTools))]
    public async Task Ferramenta_de_escrita_bloqueia_sem_flag(string toolName)
    {
        var descriptor = ToolCatalog.All.Single(t => t.Name == toolName);
        if (!string.Equals(descriptor.Risk, "write", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var handler = new StubHandler { Response = SampleJson };
        var (instance, method) = Create(toolName, handler, enableWrites: false);
        var args = DummyArgs(method);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => InvokeAsync(instance, method, args));
        Assert.Contains("DT_ENABLE_WRITES", ex.Message);
        Assert.Equal(0, handler.Calls);
    }

    private const string SampleJson = """
        {
          "problemId": "P-1",
          "displayId": "P-1",
          "affectedEntities": [
            { "entityId": { "id": "SERVICE-1", "type": "SERVICE" }, "name": "api" }
          ],
          "result": {
            "records": [],
            "metadata": { "grail": { "scannedBytes": 1 } }
          },
          "ok": true
        }
        """;

    private static (object Instance, MethodInfo Method) Create(string toolName, StubHandler handler, bool enableWrites)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DT_ENVIRONMENT"] = "https://abc12345.apps.dynatrace.com",
            ["DT_ENABLE_WRITES"] = enableWrites ? "true" : "false",
        };
        var config = new McpConfig(name => map.TryGetValue(name, out var value) ? value : null);
        var client = new DynatraceClient(config, new FakeTokenProvider(), new HostAllowList(config), handler);
        var budget = new GrailBudget(config);
        var grail = new GrailQueryService(client, budget);
        object tools = toolName is not null && typeof(InvestigatorTools).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Any(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName)
            ? new InvestigatorTools(client, grail)
            : new DynatraceTools(client, new MutationGuard(config), budget, grail);
        var method = tools.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .FirstOrDefault(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name == toolName)
            ?? throw new InvalidOperationException($"Ferramenta não encontrada: {toolName}");
        return (tools, method);
    }

    private static object?[] DummyArgs(MethodInfo method) =>
        method.GetParameters().Select(Dummy).ToArray();

    private static object? Dummy(ParameterInfo parameter)
    {
        if (parameter.Name is "confirm")
        {
            return true;
        }

        if (parameter.HasDefaultValue)
        {
            return parameter.DefaultValue;
        }

        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (type == typeof(bool))
        {
            return true;
        }

        if (type == typeof(int))
        {
            return 1;
        }

        if (type != typeof(string))
        {
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        return parameter.Name switch
        {
            "dql" => "fetch logs | limit 1",
            "traceId" => "abc123trace",
            "service" => "checkout",
            "from" => "-1h",
            "name" => "teste-local",
            "content" => """[{"type":"markdown","text":"ok"}]""",
            "to" => "dev@empresa.local",
            "subject" => "teste",
            "body" => "corpo",
            "title" => "evento",
            "channel" => "#ops",
            "message" => "alerta",
            "analyzerId" => "analyzer.1",
            "text" => "liste serviços",
            "problemId" => "P-1",
            "entityId" => "SERVICE-1",
            "metric" => "builtin:host.cpu.usage",
            _ => "App",
        };
    }

    private static async Task<string> InvokeAsync(object instance, MethodInfo method, object?[] args)
    {
        object? result;
        try
        {
            result = method.Invoke(instance, args);
        }
        catch (TargetInvocationException ex)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException ?? ex).Throw();
            throw;
        }

        switch (result)
        {
            case Task<string> typed:
                return await typed;
            case Task task:
                await task;
                return "ok";
            case string text:
                return text;
            default:
                return result?.ToString() ?? string.Empty;
        }
    }
}
