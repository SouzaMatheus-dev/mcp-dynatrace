namespace McpDynatrace.Dql;

internal static class InvestigationQueries
{
    private const string RootExpr = "(request.is_root_span == true or transaction.is_root_span == true)";
    private const string FailedExpr = "(request.is_failed == true or transaction.is_failed == true or http.response.status_code >= 500)";
    private const string ExceptionExpr = "iAny(span.events[][span_event.name] == \"exception\")";

    public static string Coverage(string? service, string? from, string? to = null) => $$"""
        fetch spans, {{DqlText.FromClause(from, to)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize
            spans = count(),
            traces = countDistinct(trace.id),
            roots = countIf({{RootExpr}}),
            services = countDistinct(service.name),
            withHttp = countIf(isNotNull(http.response.status_code)),
            withExceptions = countIf({{ExceptionExpr}}),
            withDb = countIf(isNotNull(db.system) or isNotNull(db.query.text)),
            withMessaging = countIf(isNotNull(messaging.system)),
            withK8s = countIf(isNotNull(k8s.cluster.name) or isNotNull(k8s.pod.name))
        """;

    public static string ServiceHealth(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter {{RootExpr}}
        | summarize
            requests = count(),
            failed = countIf({{FailedExpr}}),
            http5xx = countIf(http.response.status_code >= 500),
            http2xx = countIf(http.response.status_code >= 200 and http.response.status_code < 300),
            exceptions = countIf({{ExceptionExpr}}),
            p50 = percentile(duration, 50),
            p95 = percentile(duration, 95),
            p99 = percentile(duration, 99)
          , by: { service.name, endpoint.name }
        | fieldsAdd failureRate = if(requests > 0, 100.0 * toDouble(failed) / toDouble(requests), else: 0.0)
        | sort failed desc, p95 desc
        | limit 40
        """;

    public static string SilentFailures(string? service, string? from, int limit) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize {
            successRoots = countIf({{RootExpr}} and http.response.status_code >= 200 and http.response.status_code < 400),
            failedRoots = countIf({{RootExpr}} and {{FailedExpr}}),
            failedSpans = countIf({{FailedExpr}}),
            exceptionSpans = countIf({{ExceptionExpr}}),
            totalSpans = count(),
            services = toString(arrayRemoveNulls(collectDistinct(service.name))),
            endpoints = toString(arrayRemoveNulls(collectDistinct(endpoint.name)))
          }, by: { trace.id }
        | filter successRoots > 0
        | filter failedSpans > 0 or exceptionSpans > 0
        | sort failedSpans desc, exceptionSpans desc
        | limit {{limit}}
        """;

    public static string SilentFailureIndicators(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize {
            roots = countIf({{RootExpr}}),
            httpSuccess = countIf({{RootExpr}} and http.response.status_code >= 200 and http.response.status_code < 400),
            explicitFailures = countIf({{RootExpr}} and {{FailedExpr}}),
            traces = countDistinct(trace.id)
          }
        """;

    public static string TraceSpans(string traceId, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.TraceFilter(traceId)}}
        | fields start_time, duration, trace.id, span.id, span.parent_id, span.kind, service.name, endpoint.name, http.response.status_code, request.is_root_span, request.is_failed, span.events
        | sort start_time asc
        | limit 300
        """;

    public static string Dependencies(string? service, string? from, string? to = null) => $$"""
        fetch spans, {{DqlText.FromClause(from, to)}}
        {{DqlText.ServiceFilter(service)}}
        | filter span.kind == "client" or isNotNull(server.address) or isNotNull(db.system) or isNotNull(messaging.system)
        | summarize
            calls = count(),
            failures = countIf({{FailedExpr}} or {{ExceptionExpr}}),
            p95 = percentile(duration, 95),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, server.address, db.system, messaging.system, endpoint.name }
        | sort calls desc
        | limit 50
        """;

    public static string DependencyFailures(string? service, string? dependency, string? from, string? to = null) => $$"""
        fetch spans, {{DqlText.FromClause(from, to)}}
        {{DqlText.ServiceFilter(service)}}
        | filter span.kind == "client" or isNotNull(server.address) or isNotNull(db.system) or isNotNull(messaging.system)
        | filter {{FailedExpr}} or {{ExceptionExpr}} or http.response.status_code >= 400
        {{DependencyFilter(dependency)}}
        | summarize
            failures = count(),
            onset = min(start_time),
            lastSeen = max(start_time),
            statuses = collectDistinct(http.response.status_code),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, server.address, db.system, messaging.system, endpoint.name, http.response.status_code }
        | sort failures desc
        | limit 20
        """;

    private static string DependencyFilter(string? dependency)
    {
        if (string.IsNullOrWhiteSpace(dependency))
        {
            return string.Empty;
        }

        var value = DqlText.Escape(dependency.Trim());
        return $"""
            | filter contains(toString(server.address), "{value}") or contains(toString(endpoint.name), "{value}") or contains(toString(db.system), "{value}") or contains(toString(messaging.system), "{value}")
            """;
    }

    public static string Bottlenecks(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize
            calls = count(),
            p95 = percentile(duration, 95),
            avgDuration = avg(duration),
            failures = countIf({{FailedExpr}}),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, endpoint.name, span.kind }
        | sort p95 desc
        | limit 40
        """;

    public static string HandledExceptions(string? service, string? from, int limit) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter {{ExceptionExpr}}
        | filter not({{FailedExpr}})
        | expand span.events
        | filter span.events[span_event.name] == "exception"
        | fields start_time, trace.id, span.id, service.name, endpoint.name, http.response.status_code, exception.type = span.events[exception.type], exception.message = span.events[exception.message]
        | limit {{limit}}
        """;

    public static string RetryFallback(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter contains(toString(span.name), "retry")
            or contains(toString(endpoint.name), "retry")
            or contains(toString(span.name), "fallback")
            or contains(toString(endpoint.name), "fallback")
            or contains(toString(span.name), "circuit")
            or isNotNull(retry.count)
            or isNotNull(http.request.resend_count)
        | summarize
            calls = count(),
            failures = countIf({{FailedExpr}} or {{ExceptionExpr}}),
            p95 = percentile(duration, 95),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, span.name, endpoint.name }
        | sort calls desc
        | limit 40
        """;

    public static string Database(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter isNotNull(db.system) or isNotNull(db.query.text) or isNotNull(db.statement)
        | summarize
            calls = count(),
            failures = countIf({{FailedExpr}} or {{ExceptionExpr}}),
            p95 = percentile(duration, 95),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, db.system, db.namespace, db.query.text }
        | sort p95 desc
        | limit 40
        """;

    public static string Infrastructure(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize
            spans = count(),
            p95 = percentile(duration, 95),
            failures = countIf({{FailedExpr}})
          , by: { host.name, k8s.cluster.name, k8s.namespace.name, k8s.pod.name, k8s.deployment.name }
        | sort failures desc, p95 desc
        | limit 40
        """;

    public static string KubernetesEvents(string? from) => $$"""
        fetch events, {{DqlText.FromClause(from)}}
        | filter contains(toString(event.type), "KUBERNETES") or contains(toString(event.kind), "KUBERNETES")
        | fields timestamp, event.type, event.kind, event.name, k8s.cluster.name, k8s.namespace.name, k8s.pod.name
        | sort timestamp desc
        | limit 40
        """;

    public static string Runtime(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize
            spans = count(),
            exceptions = countIf({{ExceptionExpr}}),
            p95 = percentile(duration, 95)
          , by: { service.name, telemetry.sdk.language, telemetry.sdk.name, process.runtime.name }
        | sort exceptions desc
        | limit 40
        """;

    public static string RuntimeExceptions(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter {{ExceptionExpr}}
        | expand span.events
        | filter span.events[span_event.name] == "exception"
        | summarize count = count(), sampleTrace = takeAny(trace.id), by: { service.name, exception.type = span.events[exception.type] }
        | sort count desc
        | limit 30
        """;

    public static string Messaging(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter isNotNull(messaging.system) or contains(toString(span.name), "kafka") or contains(toString(span.name), "rabbit")
        | summarize
            calls = count(),
            failures = countIf({{FailedExpr}} or {{ExceptionExpr}}),
            p95 = percentile(duration, 95),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, messaging.system, messaging.destination.name, messaging.operation }
        | sort failures desc, p95 desc
        | limit 40
        """;

    public static string Correlate(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter {{FailedExpr}} or {{ExceptionExpr}}
        | fields start_time, trace.id, span.id, service.name, endpoint.name, http.response.status_code, duration
        | sort start_time desc
        | limit 30
        """;

    public static string Logs(string? query, string? from, string? to = null) => $$"""
        fetch logs, {{DqlText.FromClause(from, to)}}
        {{(string.IsNullOrWhiteSpace(query) ? "| filter isNotNull(content) or isNotNull(MessageTemplate)" : $"| filter contains(coalesce(content, MessageTemplate), \"{DqlText.Escape(query)}\")")}}
        | sort timestamp desc
        | limit 40
        """;

    public static string ServiceEntities(string? service, string? from = null, string? to = null) => $$"""
        fetch dt.entity.service
        {{(string.IsNullOrWhiteSpace(service) ? "" : $"| filter contains(entity.name, \"{DqlText.Escape(service)}\")")}}
        | fields id, entity.name, entity.type
        | limit 50
        """;

    public static string FindEntities(string name) => $$"""
        fetch dt.entity.service
        | filter contains(entity.name, "{{DqlText.Escape(name)}}")
        | fields id, entity.name, entity.type
        | limit 25
        | append [
            fetch dt.entity.host
            | filter contains(entity.name, "{{DqlText.Escape(name)}}")
            | fields id, entity.name, entity.type
            | limit 25
        ]
        | append [
            fetch dt.entity.process_group
            | filter contains(entity.name, "{{DqlText.Escape(name)}}")
            | fields id, entity.name, entity.type
            | limit 25
        ]
        """;

    public static string DavisProblems(string? from) => $$"""
        fetch dt.davis.problems, {{DqlText.FromClause(from ?? "now-24h")}}
        | filter not(dt.davis.is_duplicate)
        | fields display_id, event.status, event.category, event.name, event.start, event.end, root_cause_entity_name
        | sort event.start desc
        | limit 20
        """;

    public static string TopExceptions(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter {{ExceptionExpr}}
        | expand span.events
        | filter span.events[span_event.name] == "exception"
        | summarize occurrences = count(), sampleTrace = takeAny(trace.id), by: { exception.type = span.events[exception.type] }
        | sort occurrences desc
        | limit 5
        """;

    public static string Deployments(string? from) => $$"""
        fetch events, {{DqlText.FromClause(from)}}
        | filter contains(toString(event.type), "DEPLOY")
            or contains(toString(event.kind), "DEPLOY")
            or contains(toString(event.name), "deploy")
            or contains(toString(event.type), "CUSTOM_DEPLOYMENT")
        | fields timestamp, event.type, event.name, dt.entity.service, dt.entity.process_group
        | sort timestamp desc
        | limit 40
        """;

    public static string BusinessOutcomes(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | filter isNotNull(business.outcome) or isNotNull(business.operation) or isNotNull(business.fallback.used)
        | summarize
            calls = count(),
            sampleTrace = takeAny(trace.id)
          , by: { service.name, business.operation, business.outcome, business.fallback.used, business.fallback.reason }
        | sort calls desc
        | limit 40
        """;

    public static string ObservabilityGaps(string? service, string? from) => $$"""
        fetch spans, {{DqlText.FromClause(from)}}
        {{DqlText.ServiceFilter(service)}}
        | summarize
            spans = count(),
            missingService = countIf(isNull(service.name)),
            missingTrace = countIf(isNull(trace.id)),
            missingHttp = countIf({{RootExpr}} and isNull(http.response.status_code)),
            missingDuration = countIf(isNull(duration)),
            missingEntity = countIf(isNull(dt.entity.service)),
            withBusiness = countIf(isNotNull(business.outcome))
        """;
}
