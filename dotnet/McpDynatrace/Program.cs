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
builder.Services.AddSingleton<DynatraceTools>();
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInstructions =
            "Especialista em Dynatrace corporativo. SaaS Platform usa SSO OAuth PKCE; Managed/Classic usa DT_API_TOKEN. " +
            "Consultas Grail/DQL, Copilot, notebooks e Slack só existem no Platform. " +
            "Mutações exigem DT_ENABLE_WRITES=true e confirm=true. " +
            "Comece por get_environment_info. Prefira generate_dql_from_natural_language + verify_dql antes de execute_dql.";
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
