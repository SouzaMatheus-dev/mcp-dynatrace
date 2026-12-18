using System.Text.Json;

namespace McpDynatrace.Catalog;

public static class ToolCatalog
{
    public static IReadOnlyList<ToolDescriptor> All { get; } = Load();

    public static IReadOnlyList<string> Names => All.Select(t => t.Name).ToArray();

    private static IReadOnlyList<ToolDescriptor> Load()
    {
        using var stream = typeof(ToolCatalog).Assembly.GetManifestResourceStream("McpDynatrace.Catalog.tools.json")
            ?? throw new InvalidOperationException("Manifesto tools.json não encontrado.");
        return JsonSerializer.Deserialize<List<ToolDescriptor>>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? [];
    }
}

public sealed record ToolDescriptor(string Name, string Area, string Risk, string Edition);
