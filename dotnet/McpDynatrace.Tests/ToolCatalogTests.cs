using System.Reflection;
using McpDynatrace.Catalog;
using ModelContextProtocol.Server;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class ToolCatalogTests
{
    [Fact]
    public void Manifest_has_exactly_25_tools()
    {
        Assert.Equal(25, ToolCatalog.All.Count);
        Assert.Equal(25, ToolCatalog.Names.Distinct().Count());
    }

    [Fact]
    public void Assembly_registers_every_catalog_tool()
    {
        var names = typeof(McpDynatrace.Tools.DynatraceTools).Assembly
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.Ordinal)!;

        var missing = ToolCatalog.Names.Where(n => !names.Contains(n)).ToArray();
        Assert.True(missing.Length == 0, "Ferramentas sem implementação: " + string.Join(", ", missing));
        Assert.Equal(25, names.Count);
    }

    [Fact]
    public void Dql_viewer_resource_is_embedded()
    {
        using var stream = typeof(McpDynatrace.Resources.DqlResultsResource).Assembly
            .GetManifestResourceStream("McpDynatrace.Resources.execute-dql.html");
        Assert.NotNull(stream);
        using var reader = new StreamReader(stream!);
        var html = reader.ReadToEnd();
        Assert.Contains("DQL Results Viewer", html);
    }
}
