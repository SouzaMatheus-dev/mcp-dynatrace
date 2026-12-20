using McpDynatrace.Services;
using McpDynatrace.Tools;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class SecurityTests
{
    [Fact]
    public void Host_allow_list_blocks_ssrf()
    {
        var config = NewConfig();
        var list = new HostAllowList(config);
        list.EnsureAllowed(new Uri("https://abc.apps.dynatrace.com/platform/x"));
        list.EnsureAllowed(new Uri("https://sso.dynatrace.com/oauth2/authorize"));
        Assert.Throws<InvalidOperationException>(() => list.EnsureAllowed(new Uri("https://evil.test/x")));
        Assert.Throws<InvalidOperationException>(() => list.EnsureAllowed(new Uri("http://abc.apps.dynatrace.com/x")));
    }

    [Fact]
    public void Managed_requires_api_token_and_hides_grail()
    {
        var config = NewConfig(("DT_ENVIRONMENT", "https://managed.empresa.local"), ("DT_API_TOKEN", "dt0c01.token"));
        Assert.Equal(DynatraceEdition.ManagedClassic, config.Edition);
        Assert.Equal(DynatraceAuthMode.ApiToken, config.ResolveAuthMode());
    }

    [Fact]
    public void Saas_defaults_to_oauth_interactive()
    {
        var config = NewConfig();
        Assert.Equal(DynatraceEdition.SaasPlatform, config.Edition);
        Assert.Equal(DynatraceAuthMode.OAuthInteractive, config.ResolveAuthMode());
        Assert.Equal(McpConfig.DefaultPublicClientId, config.EffectiveClientId);
    }

    [Fact]
    public void Mutation_guard_and_redactor()
    {
        var guard = new MutationGuard(NewConfig());
        Assert.Throws<InvalidOperationException>(() => guard.EnsureAllowed("send_email", true));
        var enabled = new MutationGuard(NewConfig(("DT_ENABLE_WRITES", "true")));
        enabled.EnsureAllowed("send_email", true);
        Assert.Contains("[REDACTED]", SecretRedactor.Redact("Authorization: Bearer abc token=xyz"));
    }

    [Fact]
    public async Task Platform_tools_fail_on_managed()
    {
        var config = NewConfig(("DT_ENVIRONMENT", "https://managed.empresa.local"), ("DT_API_TOKEN", "dt0c01.x"));
        var client = new DynatraceClient(config, new FakeTokenProvider(), new HostAllowList(config), new StubHandler());
        var budget = new GrailBudget(config);
        var tools = new DynatraceTools(client, new MutationGuard(config), budget, new GrailQueryService(client, budget));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.ExecuteDql("fetch logs"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tools.ChatWithDavisCopilot("oi"));
    }

    [Fact]
    public async Task List_problems_uses_environment_api()
    {
        var handler = new StubHandler { Response = """{"problems":[]}""" };
        var config = NewConfig();
        var client = new DynatraceClient(config, new FakeTokenProvider(), new HostAllowList(config), handler);
        var budget = new GrailBudget(config);
        var tools = new DynatraceTools(client, new MutationGuard(config), budget, new GrailQueryService(client, budget));
        var json = await tools.ListProblems();
        Assert.Contains("problems", json);
        Assert.Contains("/api/v2/problems", handler.LastRequest!.RequestUri!.ToString());
        Assert.Contains(".live.dynatrace.com", handler.LastRequest.RequestUri.Host);
    }

    [Fact]
    public void Grail_budget_blocks_when_exceeded()
    {
        var config = NewConfig(("DT_GRAIL_QUERY_BUDGET_GB", "0.000000001"));
        var budget = new GrailBudget(config);
        budget.Add(10_000);
        Assert.Throws<InvalidOperationException>(() => budget.EnsureAvailable());
        budget.Reset();
        budget.EnsureAvailable();
    }

    private static McpConfig NewConfig(params (string Key, string Value)[] extra)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DT_ENVIRONMENT"] = "https://abc12345.apps.dynatrace.com",
        };
        foreach (var (key, value) in extra)
        {
            map[key] = value;
        }

        return new McpConfig(name => map.TryGetValue(name, out var value) ? value : null);
    }
}
