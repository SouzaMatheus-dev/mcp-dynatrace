using McpDynatrace.Dql;
using McpDynatrace.Investigation;
using McpDynatrace.Services;
using McpDynatrace.Tools;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class InvestigationTests
{
    [Fact]
    public void Silent_failure_query_exige_sucesso_http_e_falha_interna()
    {
        var dql = InvestigationQueries.SilentFailures("checkout", "-1h", 20);
        Assert.Contains("request.is_root_span", dql);
        Assert.Contains("http.response.status_code", dql);
        Assert.Contains("span.events", dql);
        Assert.Contains("successRoots > 0", dql);
        Assert.Contains("checkout", dql);
    }

    [Fact]
    public void Diagnostico_sem_spans_nao_afirma_saude()
    {
        var coverage = QueryOutcome.Ok("coverage", "fetch spans", """{"records":[{"spans":0}]}""");
        Assert.Equal("INCONCLUSIVE", Diagnosis.CoverageVerdict(coverage));

        var empty = QueryOutcome.Ok("coverage", "fetch spans", """{"records":[]}""");
        var json = Diagnosis.Build(
            "analyze_service_health",
            "OBSERVED_OK",
            "high",
            "sem dados",
            "checkout",
            "-1h",
            [empty]);
        Assert.Contains("INCONCLUSIVE", json);
        Assert.Contains("principle", json);
        Assert.DoesNotContain("\"verdict\":\"HEALTHY\"", json);
        Assert.DoesNotContain("\"verdict\":\"OBSERVED_OK\"", json);
    }

    [Fact]
    public async Task Investigator_managed_recusa_platform()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DT_ENVIRONMENT"] = "https://managed.empresa.local",
            ["DT_API_TOKEN"] = "dt0c01.x",
        };
        var config = new McpConfig(name => map.TryGetValue(name, out var value) ? value : null);
        var client = new DynatraceClient(config, new FakeTokenProvider(), new HostAllowList(config), new StubHandler());
        var tools = new InvestigatorTools(client, new GrailQueryService(client, new GrailBudget(config)));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => tools.DetectSilentFailures());
        Assert.Contains("Platform/Grail", ex.Message);
    }
}
