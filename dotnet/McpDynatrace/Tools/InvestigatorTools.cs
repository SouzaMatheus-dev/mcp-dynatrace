using System.ComponentModel;
using McpDynatrace.Dql;
using McpDynatrace.Investigation;
using McpDynatrace.Services;
using ModelContextProtocol.Server;

namespace McpDynatrace.Tools;

[McpServerToolType]
public sealed class InvestigatorTools
{
    private readonly DynatraceClient _client;
    private readonly GrailQueryService _grail;

    public InvestigatorTools(DynatraceClient client, GrailQueryService grail)
    {
        _client = client;
        _grail = grail;
    }

    [McpServerTool(Name = "analyze_service_health"), Description("Avalia a saúde real de um serviço: HTTP, falhas internas, latência e cobertura de spans.")]
    public async Task<string> AnalyzeServiceHealth(string? service = null, string? from = "-1h", string? to = null, bool includeQueries = false)
    {
        _client.EnsurePlatform("analyze_service_health");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from, to));
        var health = await _grail.TryExecuteAsync("service_health", InvestigationQueries.ServiceHealth(service, from));
        var silent = await _grail.TryExecuteAsync("silent_failures", InvestigationQueries.SilentFailures(service, from, 20));
        var layers = new List<QueryOutcome> { coverage, health, silent };
        if (!coverage.Success || Diagnosis.ReadLong(coverage.Json, "spans") == 0)
        {
            layers.Add(await _grail.TryExecuteAsync("logs", InvestigationQueries.Logs(service, from, to)));
            layers.Add(await _grail.TryExecuteAsync("entities", InvestigationQueries.ServiceEntities(service, from, to)));
        }

        var spans = Diagnosis.ReadLong(coverage.Json, "spans");
        var verdict = Diagnosis.CoverageVerdict(coverage);
        var findings = new List<string>();
        if (health.RecordCount > 0)
        {
            findings.Add($"Foram agregados {health.RecordCount} grupos de endpoint/serviço.");
        }

        if (silent.RecordCount > 0)
        {
            verdict = "DEGRADED";
            findings.Add($"{silent.RecordCount} traces com HTTP de sucesso e falha/exceção interna.");
        }
        else if (health.Success && health.RecordCount > 0 && verdict == "OBSERVED_OK")
        {
            findings.Add("Há tráfego observado. Saúde só pode ser afirmada depois de cruzar falhas internas, dependências e pontos cegos.");
        }

        if (spans == 0)
        {
            findings.Add("Nenhum span encontrado no período. Isso é ponto cego, não prova de saúde.");
        }

        return Diagnosis.Build(
            "analyze_service_health",
            verdict,
            silent.RecordCount > 0 ? "high" : "medium",
            spans == 0
                ? "Sem spans suficientes para avaliar a saúde real do serviço."
                : "Saúde avaliada por requests, falhas, latência e traces com degradação mascarada.",
            service,
            from,
            layers,
            findings,
            actions: ["Se o veredito for DEGRADED, execute detect_silent_failures e analyze_distributed_trace nos trace.id retornados."],
            limitations: spans == 0 ? ["Instrumentação de traces ausente ou filtro de serviço sem correspondência. A análise caiu para logs/entidades."] : [],
            includeQueries: includeQueries);
    }

    [McpServerTool(Name = "detect_silent_failures"), Description("Identifica traces com HTTP 2xx/3xx na raiz e falha ou exceção interna na mesma cadeia.")]
    public async Task<string> DetectSilentFailures(string? service = null, string? from = "-1h", int? limit = 40)
    {
        _client.EnsurePlatform("detect_silent_failures");
        var indicators = await _grail.TryExecuteAsync("indicators", InvestigationQueries.SilentFailureIndicators(service, from));
        var traces = await _grail.TryExecuteAsync("silent_traces", InvestigationQueries.SilentFailures(service, from, limit ?? 40));
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));

        var verdict = traces.RecordCount > 0 ? "DEGRADED" : Diagnosis.CoverageVerdict(coverage);
        var summary = traces.RecordCount > 0
            ? $"Há {traces.RecordCount} traces em que a request raiz parece sucesso, mas a cadeia contém falha ou exceção."
            : "Nenhum trace com sucesso mascarado foi encontrado. Sem cobertura de spans isso permanece inconclusivo.";

        return Diagnosis.Build(
            "detect_silent_failures",
            verdict,
            traces.RecordCount > 0 ? "high" : "medium",
            summary,
            service,
            from,
            [coverage, indicators, traces],
            traces.RecordCount > 0
                ? ["HTTP 200 na raiz não encerra a investigação.", "Reconstrua os traces listados com analyze_distributed_trace."]
                : ["Nenhum silent failure observado nas consultas atuais."],
            actions: ["Validar hierarquia dos spans dos trace.id retornados.", "Cruzar com analyze_handled_exceptions e analyze_retry_and_fallback."],
            limitations: ["Campos de root/failed request podem variar entre request.* e transaction.* conforme a geração do tenant."]);
    }

    [McpServerTool(Name = "analyze_root_cause"), Description("Investiga causa raiz com Davis, traces, falhas silenciosas e hipóteses descartáveis.")]
    public async Task<string> AnalyzeRootCause(string? problemId = null, string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_root_cause");
        string? problemJson = null;
        string? problemError = null;
        if (!string.IsNullOrWhiteSpace(problemId))
        {
            try
            {
                problemJson = await _client.EnvGetAsync($"/api/v2/problems/{Uri.EscapeDataString(problemId)}");
            }
            catch (Exception ex)
            {
                problemError = ex.Message;
            }
        }
        else
        {
            try
            {
                problemJson = await _client.EnvGetAsync("/api/v2/problems", new Dictionary<string, string?>
                {
                    ["from"] = "now" + DqlText.Window(from),
                    ["pageSize"] = "10",
                });
            }
            catch (Exception ex) when (ex.Message.Contains("HTTP 403", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("HTTP 404", StringComparison.OrdinalIgnoreCase))
            {
                var fallback = await _grail.TryExecuteAsync("davis_problems", InvestigationQueries.DavisProblems(from));
                problemJson = fallback.Json;
                problemError = fallback.Error;
            }
            catch (Exception ex)
            {
                problemError = ex.Message;
            }
        }

        var silent = await _grail.TryExecuteAsync("silent_failures", InvestigationQueries.SilentFailures(service, from, 15));
        var bottlenecks = await _grail.TryExecuteAsync("bottlenecks", InvestigationQueries.Bottlenecks(service, from));
        var deps = await _grail.TryExecuteAsync("dependencies", InvestigationQueries.Dependencies(service, from));
        var db = await _grail.TryExecuteAsync("database", InvestigationQueries.Database(service, from));
        var infra = await _grail.TryExecuteAsync("infrastructure", InvestigationQueries.Infrastructure(service, from));

        var findings = new List<string>();
        if (!string.IsNullOrWhiteSpace(problemJson))
        {
            findings.Add("Davis/Problems consultado e incluído como evidência causal.");
        }

        if (silent.RecordCount > 0)
        {
            findings.Add("Há degradação mascarada por sucesso HTTP.");
        }

        if (deps.RecordCount > 0)
        {
            findings.Add("Dependências de saída observadas; validar timeout, 5xx e p95.");
        }

        var discarded = new List<string>();
        if (db.Success && db.RecordCount == 0)
        {
            discarded.Add("Sem spans de banco no período — hipótese de DB não sustentada pelos traces, mas pode ser ponto cego.");
        }

        if (infra.Success && Diagnosis.ReadLong(infra.Json, "failures") == 0 && infra.RecordCount > 0)
        {
            discarded.Add("Infraestrutura observada sem falhas agregadas neste recorte.");
        }

        var verdict = silent.RecordCount > 0 || bottlenecks.RecordCount > 0 ? "DEGRADED" : "INCONCLUSIVE";
        if (!string.IsNullOrWhiteSpace(problemJson) && silent.RecordCount == 0)
        {
            verdict = "FAILED";
        }

        var diagnosis = Diagnosis.Build(
            "analyze_root_cause",
            verdict,
            "medium",
            "Causa raiz candidata deve ser a hipótese com evidência em Davis, traces e dependências. Hipótese sem dado permanece em aberto.",
            service,
            from,
            [silent, bottlenecks, deps, db, infra],
            findings,
            discarded,
            ["Confirmar a hipótese no trace distribuído.", "Não encerrar a investigação só com o título do problema Davis."],
            problemError is null ? [] : [$"Falha ao consultar Problems API: {problemError}"]);

        return diagnosis.TrimEnd('}') + $",\"problem\":{problemJson ?? "null"}}}";
    }

    [McpServerTool(Name = "analyze_dependency_failures"), Description("Uma chamada: dependência, status HTTP, onset, última falha e trace de amostra. Use antes de abrir traces ou logs.")]
    public async Task<string> AnalyzeDependencyFailures(
        string? service = null,
        string? dependency = null,
        string? from = "-1h",
        string? to = null,
        bool includeQueries = false)
    {
        _client.EnsurePlatform("analyze_dependency_failures");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from, to));
        var failures = await _grail.TryExecuteAsync("dependency_failures", InvestigationQueries.DependencyFailures(service, dependency, from, to));
        var layers = new List<QueryOutcome> { coverage, failures };
        if (!failures.Success || failures.RecordCount == 0)
        {
            layers.Add(await _grail.TryExecuteAsync("dependencies", InvestigationQueries.Dependencies(service, from, to)));
            layers.Add(await _grail.TryExecuteAsync("logs", InvestigationQueries.Logs(dependency ?? service, from, to)));
        }

        var verdict = failures.RecordCount > 0
            ? "FAILED"
            : Diagnosis.CoverageVerdict(coverage);
        return Diagnosis.Build(
            "analyze_dependency_failures",
            verdict,
            failures.RecordCount > 0 ? "high" : "medium",
            failures.RecordCount > 0
                ? $"Há {failures.RecordCount} grupos de falha de dependência com status HTTP e onset."
                : "Nenhuma falha de dependência observada na janela. Sem spans isso permanece inconclusivo.",
            service,
            from,
            layers,
            failures.RecordCount > 0
                ? ["Cada grupo traz dependência, http.response.status_code, onset e sampleTrace."]
                : ["Sem falha de dependência no recorte atual."],
            actions: ["Se houver sampleTrace, abra analyze_distributed_trace só nesse id."],
            limitations: failures.RecordCount == 0
                ? ["Ausência de falha de dependência não prova saúde do serviço."]
                : [],
            includeQueries: includeQueries,
            includeRecords: false,
            topFindings: Diagnosis.CompactRecords(failures.Json));
    }

    [McpServerTool(Name = "get_service_summary"), Description("Resumo de saúde em uma chamada: vazão, erro, latência, top exceção e problemas Davis.")]
    public async Task<string> GetServiceSummary(string service, string? from = "-1h")
    {
        _client.EnsurePlatform("get_service_summary");
        var health = await _grail.TryExecuteAsync("service_health", InvestigationQueries.ServiceHealth(service, from), 40);
        var exceptions = await _grail.TryExecuteAsync("top_exceptions", InvestigationQueries.TopExceptions(service, from), 5);
        var problems = await _grail.TryExecuteAsync("davis_problems", InvestigationQueries.DavisProblems(from), 20);
        var requests = SumField(health.Json, "requests");
        var failed = SumField(health.Json, "failed");
        var http5xx = SumField(health.Json, "http5xx");
        var p50 = MaxField(health.Json, "p50");
        var p95 = MaxField(health.Json, "p95");
        var topException = FirstRecord(exceptions.Json);
        var activeProblems = CountActiveProblems(problems.Json);
        var failureRate = requests > 0 ? Math.Round(100.0 * failed / requests, 2) : 0;
        var verdict = !health.Success || requests == 0
            ? "INCONCLUSIVE"
            : failed > 0 || activeProblems > 0
                ? "DEGRADED"
                : "OBSERVED_OK";

        return JsonUtil.Serialize(new
        {
            tool = "get_service_summary",
            service,
            period = DqlText.Window(from),
            verdict,
            principle = Diagnosis.Principle,
            requests,
            failed,
            http5xx,
            failureRate,
            p50,
            p95,
            topException,
            davisProblems = activeProblems,
            limitations = new[]
            {
                health.Success ? null : health.Error,
                exceptions.Success ? null : exceptions.Error,
                problems.Success ? null : problems.Error,
                requests == 0 ? "Sem requests no período. Ausência de tráfego não prova saúde." : null,
            }.Where(v => !string.IsNullOrWhiteSpace(v)),
        });
    }

    [McpServerTool(Name = "analyze_incident"), Description("Porta única do incidente: saúde, falhas silenciosas e falhas de dependência numa resposta compacta.")]
    public async Task<string> AnalyzeIncident(string? service = null, string? from = "-1h", string? to = null, bool includeQueries = false)
    {
        _client.EnsurePlatform("analyze_incident");
        var health = await AnalyzeServiceHealth(service, from, to, includeQueries);
        var silent = await DetectSilentFailures(service, from, 10);
        var deps = await AnalyzeDependencyFailures(service, null, from, to, includeQueries);
        return JsonUtil.Serialize(new
        {
            tool = "analyze_incident",
            principle = Diagnosis.Principle,
            service,
            period = DqlText.Window(from),
            summary = "Comece por este veredito. Abra analyze_distributed_trace só se sampleTrace vier preenchido.",
            health = Diagnosis.CompactEnvelope(health),
            silentFailures = Diagnosis.CompactEnvelope(silent),
            dependencyFailures = Diagnosis.CompactEnvelope(deps),
        });
    }

    [McpServerTool(Name = "analyze_service_dependencies"), Description("Mapeia dependências diretas de saída: HTTP, banco e mensageria.")]
    public async Task<string> AnalyzeServiceDependencies(string? service = null, string? from = "-1h", string? to = null, bool includeQueries = false)
    {
        _client.EnsurePlatform("analyze_service_dependencies");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from, to));
        var deps = await _grail.TryExecuteAsync("dependencies", InvestigationQueries.Dependencies(service, from, to));
        var layers = new List<QueryOutcome> { coverage, deps };
        if (deps.RecordCount == 0)
        {
            layers.Add(await _grail.TryExecuteAsync("entities", InvestigationQueries.ServiceEntities(service, from, to)));
            layers.Add(await _grail.TryExecuteAsync("logs", InvestigationQueries.Logs(service, from, to)));
        }

        return Diagnosis.Build(
            "analyze_service_dependencies",
            deps.RecordCount == 0 ? Diagnosis.CoverageVerdict(coverage) : "OBSERVED_OK",
            "medium",
            deps.RecordCount == 0
                ? "Nenhuma dependência de saída foi observada nos spans. A análise caiu para entidades e logs."
                : $"Foram mapeados {deps.RecordCount} grupos de dependência.",
            service,
            from,
            layers,
            ["Dependências transitivas exigem seguir o trace com analyze_distributed_trace."],
            limitations: ["O mapa cobre o que o span client/db/messaging registrou, não a topologia teórica."],
            includeQueries: includeQueries);
    }

    [McpServerTool(Name = "analyze_distributed_trace"), Description("Reconstrói a cadeia de spans de um trace.id.")]
    public async Task<string> AnalyzeDistributedTrace(string traceId, string? from = "-6h")
    {
        _client.EnsurePlatform("analyze_distributed_trace");
        var spans = await _grail.TryExecuteAsync("trace_spans", InvestigationQueries.TraceSpans(traceId, from), 300);
        var verdict = spans.RecordCount == 0 ? "INCONCLUSIVE" : "OBSERVED_OK";
        return Diagnosis.Build(
            "analyze_distributed_trace",
            verdict,
            spans.RecordCount == 0 ? "low" : "high",
            spans.RecordCount == 0
                ? "Trace não encontrado no período. Amplie a janela ou confirme o trace.id."
                : $"Cadeia reconstruída com {spans.RecordCount} spans. Procure filhos com erro, exceção ou duração dominante.",
            service: null,
            from,
            [spans],
            ["Compare o status HTTP da raiz com falhas nos spans filhos."],
            limitations: spans.RecordCount == 0 ? ["Sem spans, a cadeia não pode ser validada."] : []);
    }

    [McpServerTool(Name = "detect_performance_bottlenecks"), Description("Identifica endpoints e serviços com maior p95/duração.")]
    public async Task<string> DetectPerformanceBottlenecks(string? service = null, string? from = "-1h")
    {
        _client.EnsurePlatform("detect_performance_bottlenecks");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var bottlenecks = await _grail.TryExecuteAsync("bottlenecks", InvestigationQueries.Bottlenecks(service, from));
        return Diagnosis.Build(
            "detect_performance_bottlenecks",
            bottlenecks.RecordCount == 0 ? Diagnosis.CoverageVerdict(coverage) : "DEGRADED",
            "medium",
            bottlenecks.RecordCount == 0
                ? "Sem agregação de duração. Não conclua ausência de gargalo."
                : "Gargalos candidatos ordenados por p95. Confirme no caminho crítico do trace.",
            service,
            from,
            [coverage, bottlenecks],
            ["p95 alto em span client aponta dependência; p95 alto em server aponta processamento local."],
            actions: ["Abrir o sampleTrace do pior grupo com analyze_distributed_trace."]);
    }

    [McpServerTool(Name = "analyze_handled_exceptions"), Description("Lista exceções em spans cuja request não foi marcada como falha.")]
    public async Task<string> AnalyzeHandledExceptions(string? service = null, string? from = "-2h", int? limit = 40)
    {
        _client.EnsurePlatform("analyze_handled_exceptions");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var handled = await _grail.TryExecuteAsync("handled_exceptions", InvestigationQueries.HandledExceptions(service, from, limit ?? 40));
        return Diagnosis.Build(
            "analyze_handled_exceptions",
            handled.RecordCount > 0 ? "DEGRADED" : Diagnosis.CoverageVerdict(coverage),
            handled.RecordCount > 0 ? "high" : "medium",
            handled.RecordCount > 0
                ? "Há exceções capturadas em operações que não falharam de forma explícita."
                : "Nenhuma exceção tratada observada. Sem span.events isso é ponto cego.",
            service,
            from,
            [coverage, handled],
            ["Exceção tratada pode preservar HTTP 200 e ainda degradar a operação."],
            limitations: ["Depende de span.events com span_event.name=exception."]);
    }

    [McpServerTool(Name = "analyze_retry_and_fallback"), Description("Procura sinais de retry, fallback e circuit breaker nos spans.")]
    public async Task<string> AnalyzeRetryAndFallback(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_retry_and_fallback");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var retries = await _grail.TryExecuteAsync("retry_fallback", InvestigationQueries.RetryFallback(service, from));
        return Diagnosis.Build(
            "analyze_retry_and_fallback",
            retries.RecordCount > 0 ? "DEGRADED" : "INCONCLUSIVE",
            retries.RecordCount > 0 ? "medium" : "low",
            retries.RecordCount > 0
                ? "Há spans com nome ou atributo sugestivo de retry/fallback/circuit breaker."
                : "Nenhum sinal explícito de retry/fallback. Sem atributo customizado isso não prova ausência.",
            service,
            from,
            [coverage, retries],
            limitations:
            [
                "Retry/fallback raramente aparece sem instrumentação ou convenção de nome.",
                "Padronize business.fallback.used e dependency.retry.count para evidência assertiva.",
            ]);
    }

    [McpServerTool(Name = "analyze_database_performance"), Description("Investiga queries, duração e falhas de banco nos spans.")]
    public async Task<string> AnalyzeDatabasePerformance(string? service = null, string? from = "-1h")
    {
        _client.EnsurePlatform("analyze_database_performance");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var db = await _grail.TryExecuteAsync("database", InvestigationQueries.Database(service, from));
        var dbSpans = Diagnosis.ReadLong(coverage.Json, "withDb");
        return Diagnosis.Build(
            "analyze_database_performance",
            db.RecordCount > 0 ? "DEGRADED" : dbSpans == 0 ? "INCONCLUSIVE" : "OBSERVED_OK",
            dbSpans == 0 ? "low" : "medium",
            dbSpans == 0
                ? "Nenhum span de banco observado. Sem db.system/db.query.text não há evidência de saúde do banco."
                : "Consultas de banco agregadas por p95 e falhas.",
            service,
            from,
            [coverage, db],
            limitations: dbSpans == 0 ? ["Ponto cego: instrumentação de banco ausente nos spans."] : ["Locks e deadlocks exigem métricas/eventos do banco além dos spans."]);
    }

    [McpServerTool(Name = "analyze_infrastructure_health"), Description("Correlaciona spans com host/Kubernetes e eventos de infraestrutura.")]
    public async Task<string> AnalyzeInfrastructureHealth(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_infrastructure_health");
        var infra = await _grail.TryExecuteAsync("infrastructure", InvestigationQueries.Infrastructure(service, from));
        var events = await _grail.TryExecuteAsync("k8s_events", InvestigationQueries.KubernetesEvents(from));
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var k8s = Diagnosis.ReadLong(coverage.Json, "withK8s");
        var verdict = events.RecordCount > 0 ? "DEGRADED" : k8s == 0 && infra.RecordCount == 0 ? "INCONCLUSIVE" : "OBSERVED_OK";
        return Diagnosis.Build(
            "analyze_infrastructure_health",
            verdict,
            "medium",
            k8s == 0
                ? "Pouca ou nenhuma dimensão Kubernetes/host nos spans. Não conclua saúde de infraestrutura."
                : "Infraestrutura observada via spans e eventos.",
            service,
            from,
            [coverage, infra, events],
            limitations: ["CPU throttling, OOMKilled e HPA exigem métricas/eventos além desta agregação de spans."]);
    }

    [McpServerTool(Name = "analyze_runtime_health"), Description("Agrupa linguagem/runtime e exceções para Java, .NET e outros.")]
    public async Task<string> AnalyzeRuntimeHealth(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_runtime_health");
        var runtime = await _grail.TryExecuteAsync("runtime", InvestigationQueries.Runtime(service, from));
        var exceptions = await _grail.TryExecuteAsync("runtime_exceptions", InvestigationQueries.RuntimeExceptions(service, from));
        return Diagnosis.Build(
            "analyze_runtime_health",
            exceptions.RecordCount > 0 ? "DEGRADED" : runtime.RecordCount == 0 ? "INCONCLUSIVE" : "OBSERVED_OK",
            "medium",
            runtime.RecordCount == 0
                ? "Runtime não identificado nos spans."
                : "Runtime identificado. Exceções e p95 entram como evidência; GC/thread pool exigem métricas específicas.",
            service,
            from,
            [runtime, exceptions],
            limitations: ["Thread pool starvation, GC pause e heap não aparecem só com spans HTTP."]);
    }

    [McpServerTool(Name = "analyze_messaging_health"), Description("Investiga Kafka, RabbitMQ e spans de mensageria.")]
    public async Task<string> AnalyzeMessagingHealth(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_messaging_health");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var messaging = await _grail.TryExecuteAsync("messaging", InvestigationQueries.Messaging(service, from));
        var msgSpans = Diagnosis.ReadLong(coverage.Json, "withMessaging");
        return Diagnosis.Build(
            "analyze_messaging_health",
            messaging.RecordCount > 0 ? "DEGRADED" : msgSpans == 0 ? "INCONCLUSIVE" : "OBSERVED_OK",
            msgSpans == 0 ? "low" : "medium",
            msgSpans == 0
                ? "Sem spans de mensageria. Consumer lag e backlog não podem ser descartados."
                : "Spans de mensageria agregados por destino, falha e p95.",
            service,
            from,
            [coverage, messaging],
            limitations: ["Lag de consumer e unacked exigem métricas do broker, não só spans."]);
    }

    [McpServerTool(Name = "correlate_logs_metrics_traces"), Description("Cruza traces com falha/exceção e logs do mesmo período.")]
    public async Task<string> CorrelateLogsMetricsTraces(string? service = null, string? query = null, string? from = "-1h")
    {
        _client.EnsurePlatform("correlate_logs_metrics_traces");
        var traces = await _grail.TryExecuteAsync("failing_spans", InvestigationQueries.Correlate(service, from));
        var logs = await _grail.TryExecuteAsync("logs", InvestigationQueries.Logs(query ?? service, from));
        var silent = await _grail.TryExecuteAsync("silent_failures", InvestigationQueries.SilentFailures(service, from, 10));
        var verdict = traces.RecordCount > 0 || silent.RecordCount > 0 ? "DEGRADED" : logs.RecordCount > 0 ? "OBSERVED_OK" : "INCONCLUSIVE";
        return Diagnosis.Build(
            "correlate_logs_metrics_traces",
            verdict,
            "medium",
            "Correlação por período, serviço e texto. IDs de trace nos logs aumentam a confiança quando existirem.",
            service,
            from,
            [traces, logs, silent],
            ["Use trace.id dos spans para buscar o mesmo identificador nos logs."],
            limitations: logs.RecordCount == 0 ? ["Sem logs no recorte, a correlação fica incompleta."] : []);
    }

    [McpServerTool(Name = "analyze_deployment_impact"), Description("Lista eventos de deploy e cruza com saúde/falhas silenciosas no período.")]
    public async Task<string> AnalyzeDeploymentImpact(string? service = null, string? from = "-6h")
    {
        _client.EnsurePlatform("analyze_deployment_impact");
        var deploys = await _grail.TryExecuteAsync("deployments", InvestigationQueries.Deployments(from));
        var health = await _grail.TryExecuteAsync("service_health", InvestigationQueries.ServiceHealth(service, from));
        var silent = await _grail.TryExecuteAsync("silent_failures", InvestigationQueries.SilentFailures(service, from, 15));
        var verdict = deploys.RecordCount == 0 ? "INCONCLUSIVE" : silent.RecordCount > 0 ? "DEGRADED" : "OBSERVED_OK";
        return Diagnosis.Build(
            "analyze_deployment_impact",
            verdict,
            deploys.RecordCount == 0 ? "low" : "medium",
            deploys.RecordCount == 0
                ? "Nenhum evento de deploy encontrado. Sem marcador de release não há correlação temporal confiável."
                : "Eventos de deploy encontrados. Compare o horário com p95, falhas e silent failures.",
            service,
            from,
            [deploys, health, silent],
            limitations: ["A correlação é temporal. Confirme versão/release nos atributos do span ou nos eventos."]);
    }

    [McpServerTool(Name = "detect_observability_gaps"), Description("Aponta pontos cegos: spans sem HTTP, serviço, duração, entidade ou outcome de negócio.")]
    public async Task<string> DetectObservabilityGaps(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("detect_observability_gaps");
        var coverage = await _grail.TryExecuteAsync("coverage", InvestigationQueries.Coverage(service, from));
        var gaps = await _grail.TryExecuteAsync("gaps", InvestigationQueries.ObservabilityGaps(service, from));
        var spans = Diagnosis.ReadLong(coverage.Json, "spans");
        var business = Diagnosis.ReadLong(gaps.Json, "withBusiness");
        var findings = new List<string>();
        if (spans == 0)
        {
            findings.Add("Zero spans no período.");
        }

        if (business == 0)
        {
            findings.Add("Nenhum atributo business.outcome observado. Resultado funcional da operação está invisível.");
        }

        return Diagnosis.Build(
            "detect_observability_gaps",
            spans == 0 || business == 0 ? "INCONCLUSIVE" : "OBSERVED_OK",
            "high",
            "Pontos cegos impedem afirmar saúde. Instrumente o que a consulta mostrou ausente.",
            service,
            from,
            [coverage, gaps],
            findings,
            actions:
            [
                "Padronizar business.operation, business.outcome e business.fallback.used.",
                "Garantir spans client para dependências e db.* para banco.",
            ]);
    }

    [McpServerTool(Name = "analyze_business_outcomes"), Description("Lê outcomes de negócio instrumentados e separa rejeição funcional de falha técnica.")]
    public async Task<string> AnalyzeBusinessOutcomes(string? service = null, string? from = "-2h")
    {
        _client.EnsurePlatform("analyze_business_outcomes");
        var outcomes = await _grail.TryExecuteAsync("business_outcomes", InvestigationQueries.BusinessOutcomes(service, from));
        var silent = await _grail.TryExecuteAsync("silent_failures", InvestigationQueries.SilentFailures(service, from, 10));
        return Diagnosis.Build(
            "analyze_business_outcomes",
            outcomes.RecordCount == 0 ? "INCONCLUSIVE" : silent.RecordCount > 0 ? "DEGRADED" : "OBSERVED_OK",
            outcomes.RecordCount == 0 ? "low" : "medium",
            outcomes.RecordCount == 0
                ? "Sem business.outcome nos spans. HTTP 200 não distingue SUCCESS, DEGRADED_SUCCESS, BUSINESS_REJECTION e TECHNICAL_FAILURE."
                : "Outcomes de negócio observados e cruzados com falhas silenciosas.",
            service,
            from,
            [outcomes, silent],
            actions:
            [
                "Classificar SUCCESS, DEGRADED_SUCCESS, PARTIAL_SUCCESS, BUSINESS_REJECTION, TECHNICAL_FAILURE.",
                "Não tratar reprovação de regra de negócio como indisponibilidade.",
            ],
            limitations: outcomes.RecordCount == 0
                ? ["Convenção proposta ainda não instrumentada neste ambiente."]
                : []);
    }

    [McpServerTool(Name = "generate_incident_report"), Description("Consolida saúde, falhas silenciosas, dependências, gargalos, gaps e causa raiz em um relatório.")]
    public async Task<string> GenerateIncidentReport(string? service = null, string? problemId = null, string? from = "-2h", bool includeQueries = false)
    {
        _client.EnsurePlatform("generate_incident_report");
        var health = await AnalyzeServiceHealth(service, from, includeQueries: includeQueries);
        var silent = await DetectSilentFailures(service, from, 15);
        var deps = await AnalyzeServiceDependencies(service, from, includeQueries: includeQueries);
        var bottlenecks = await DetectPerformanceBottlenecks(service, from);
        var gaps = await DetectObservabilityGaps(service, from);
        var root = await AnalyzeRootCause(problemId, service, from);
        var business = await AnalyzeBusinessOutcomes(service, from);

        return JsonUtil.Serialize(new
        {
            tool = "generate_incident_report",
            principle = Diagnosis.Principle,
            service,
            problemId,
            period = DqlText.Window(from),
            summary = "Relatório consolidado. Leia verdict e limitations de cada bloco antes de concluir causa raiz.",
            sections = new
            {
                health = Parse(health),
                silentFailures = Parse(silent),
                dependencies = Parse(deps),
                bottlenecks = Parse(bottlenecks),
                observabilityGaps = Parse(gaps),
                businessOutcomes = Parse(business),
                rootCause = Parse(root),
            },
        });
    }

    private static object Parse(string json)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<object>(json) ?? json;
        }
        catch
        {
            return json;
        }
    }

    private static long SumField(string? json, string field)
    {
        long total = 0;
        foreach (var record in Records(json))
        {
            total += ReadNumber(record, field);
        }

        return total;
    }

    private static long MaxField(string? json, string field)
    {
        long max = 0;
        foreach (var record in Records(json))
        {
            max = Math.Max(max, ReadNumber(record, field));
        }

        return max;
    }

    private static object? FirstRecord(string? json)
    {
        var record = Records(json).FirstOrDefault();
        if (record.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            return null;
        }

        return new
        {
            type = ReadText(record, "exception.type"),
            occurrences = ReadNumber(record, "occurrences"),
            sampleTrace = ReadText(record, "sampleTrace"),
        };
    }

    private static int CountActiveProblems(string? json) =>
        Records(json).Count(record =>
            string.Equals(ReadText(record, "event.status"), "ACTIVE", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(ReadText(record, "event.status")));

    private static IEnumerable<System.Text.Json.JsonElement> Records(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            yield break;
        }

        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("records", out var records) || records.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var record in records.EnumerateArray())
        {
            yield return record.Clone();
        }
    }

    private static long ReadNumber(System.Text.Json.JsonElement record, string field)
    {
        if (!record.TryGetProperty(field, out var value))
        {
            return 0;
        }

        if (value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetInt64(out var n))
        {
            return n;
        }

        return value.ValueKind == System.Text.Json.JsonValueKind.Number && value.TryGetDouble(out var d)
            ? (long)Math.Round(d)
            : 0;
    }

    private static string? ReadText(System.Text.Json.JsonElement record, string field) =>
        record.TryGetProperty(field, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String
            ? value.GetString()
            : value.ValueKind is System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False
                ? value.ToString()
                : null;
}
