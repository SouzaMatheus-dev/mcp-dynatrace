# Ferramentas (45) + resource

Catálogo com contexto de uso para o modelo: [README da raiz](../README.md).

## Observabilidade

`list_problems`, `get_problem_details`, `investigate_problem`, `list_vulnerabilities`, `get_kubernetes_events`, `find_entity_by_name`, `get_entity_by_id`, `get_environment_info`

## Investigação SRE (SaaS)

`get_service_summary`, `analyze_incident`, `analyze_dependency_failures`, `analyze_service_health`, `detect_silent_failures`, `analyze_root_cause`, `analyze_service_dependencies`, `analyze_distributed_trace`, `detect_performance_bottlenecks`, `analyze_handled_exceptions`, `analyze_retry_and_fallback`, `analyze_database_performance`, `analyze_infrastructure_health`, `analyze_runtime_health`, `analyze_messaging_health`, `correlate_logs_metrics_traces`, `analyze_deployment_impact`, `detect_observability_gaps`, `analyze_business_outcomes`, `generate_incident_report`

Regra: HTTP 200 não prova saúde. Sem instrumentação, o veredito é `INCONCLUSIVE`.

## Grail / DQL (SaaS)

`verify_dql`, `execute_dql`, `generate_dql_from_natural_language`, `explain_dql_in_natural_language`, `list_exceptions`, `fetch_logs`, `fetch_metrics`, `extract_log_patterns`, `reset_grail_budget`

Resource: `ui://execute-dql/execute-dql.html` (DQL Results Viewer)

## Documentos (SaaS)

`search_documents`

## Inteligência (SaaS)

`chat_with_davis_copilot`, `list_davis_analyzers`, `execute_davis_analyzer`

## Mutação (`DT_ENABLE_WRITES=true` + `confirm=true`)

`create_dynatrace_notebook`, `send_email`, `send_event`, `send_slack_message`
