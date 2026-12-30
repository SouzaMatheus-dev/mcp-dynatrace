using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using McpDynatrace.Auth;
using McpDynatrace.Services;
using McpDynatrace.Tools;

var builder = Host.CreateEmptyApplicationBuilder(settings: null);

builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services.AddSingleton<McpConfig>();
builder.Services.AddSingleton<HostAllowList>();
builder.Services.AddSingleton<MutationGuard>();
builder.Services.AddSingleton<GrailBudget>();
builder.Services.AddSingleton<ITokenProvider>(sp =>
    TokenProviderFactory.Create(sp.GetRequiredService<McpConfig>(), sp.GetRequiredService<HostAllowList>()));
builder.Services.AddSingleton<DynatraceClient>();
builder.Services.AddSingleton<GrailQueryService>();
builder.Services.AddSingleton<DynatraceTools>();
builder.Services.AddSingleton<InvestigatorTools>();
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInstructions =
            "Investigador SRE para Dynatrace. SaaS Platform usa SSO OAuth PKCE; Managed/Classic usa DT_API_TOKEN. " +
            "HTTP 200 não prova saúde. Ausência de evidência de falha não é evidência de saúde. " +
            "Comece por get_environment_info e, em incidente, analyze_incident. Use analyze_dependency_failures quando a suspeita for dependência, status HTTP e onset. generate_incident_report fica para o fechamento. " +
            "Consultas Grail/DQL, Copilot, notebooks e Slack só existem no Platform. " +
            "Mutações exigem DT_ENABLE_WRITES=true e confirm=true. " +
            "Prefira as ferramentas de investigação; use execute_dql só para exploração.";
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
