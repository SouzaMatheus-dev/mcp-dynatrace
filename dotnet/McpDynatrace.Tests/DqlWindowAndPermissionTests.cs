using System.Text.Json;
using McpDynatrace.Dql;
using McpDynatrace.Investigation;
using McpDynatrace.Services;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class DqlWindowAndPermissionTests
{
    [Theory]
    [InlineData("-1h", "from:now()-1h")]
    [InlineData("now-24h", "from:now()-24h")]
    [InlineData("now()-2h", "from:now()-2h")]
    public void Janela_relativa_nao_concatena_now_duas_vezes(string input, string expected)
    {
        Assert.Equal(expected, DqlText.FromClause(input));
        Assert.DoesNotContain("now()now", DqlText.FromClause(input), StringComparison.Ordinal);
        Assert.DoesNotContain("now()2026", DqlText.FromClause(input), StringComparison.Ordinal);
    }

    [Fact]
    public void Janela_iso_e_epoch_viram_timestamp()
    {
        var iso = DqlText.FromClause("2026-12-29T10:00:00Z", "2026-12-29T11:00:00Z");
        Assert.Contains("timestamp(\"2026-12-29T10:00:00.000Z\")", iso, StringComparison.Ordinal);
        Assert.Contains("to:timestamp(\"2026-12-29T11:00:00.000Z\")", iso, StringComparison.Ordinal);

        var epoch = DqlText.FromClause("1767002400000");
        Assert.StartsWith("from:timestamp(", epoch, StringComparison.Ordinal);
        Assert.DoesNotContain("now()1767", epoch, StringComparison.Ordinal);
    }

    [Fact]
    public void Find_entity_e_service_entities_nao_usam_janela()
    {
        var entities = InvestigationQueries.ServiceEntities("checkout", "-24h");
        Assert.StartsWith("fetch dt.entity.service", entities.Trim(), StringComparison.Ordinal);
        Assert.DoesNotContain("from:", entities, StringComparison.Ordinal);
        Assert.DoesNotContain("to:", entities, StringComparison.Ordinal);
        Assert.Contains("checkout", entities, StringComparison.Ordinal);
    }

    [Fact]
    public void Coverage_usa_from_clause_parseada()
    {
        var dql = InvestigationQueries.Coverage("checkout", "2026-12-29T10:00:00Z");
        Assert.Contains("timestamp(\"2026-12-29T10:00:00.000Z\")", dql, StringComparison.Ordinal);
        Assert.DoesNotContain("now()2026", dql, StringComparison.Ordinal);
    }

    [Fact]
    public void Dependency_failures_traz_status_e_onset()
    {
        var dql = InvestigationQueries.DependencyFailures("checkout", "payments", "-1h");
        Assert.Contains("onset = min(start_time)", dql, StringComparison.Ordinal);
        Assert.Contains("http.response.status_code", dql, StringComparison.Ordinal);
        Assert.Contains("payments", dql, StringComparison.Ordinal);
    }

    [Fact]
    public void Compact_records_traz_status_onset_e_trace()
    {
        var compact = Diagnosis.CompactRecords("""
            {"records":[{"service.name":"checkout","server.address":"payments","http.response.status_code":503,"failures":12,"onset":"2026-12-29T10:00:00Z","lastSeen":"2026-12-29T10:12:00Z","sampleTrace":"abc123"}]}
            """);
        var json = JsonSerializer.Serialize(compact);
        Assert.Contains("payments", json, StringComparison.Ordinal);
        Assert.Contains("503", json, StringComparison.Ordinal);
        Assert.Contains("abc123", json, StringComparison.Ordinal);
        Assert.Contains("2026-12-29T10:00:00Z", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_bucket_permissions_vira_ponto_cego()
    {
        using var doc = JsonDocument.Parse("""
            {"records":[],"notifications":[{"severity":"WARNING","message":"MISSING_BUCKET_PERMISSIONS"}]}
            """);
        var annotated = GrailQueryService.AnnotateNotifications(doc.RootElement);
        Assert.Contains("\"permissionDenied\":true", annotated, StringComparison.Ordinal);
        Assert.Contains("INCONCLUSIVE", annotated, StringComparison.Ordinal);
        Assert.Contains("blindSpots", annotated, StringComparison.Ordinal);
    }
}
