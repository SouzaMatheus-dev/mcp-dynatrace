using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpDynatrace.Resources;

[McpServerResourceType]
public sealed class DqlResultsResource
{
    [McpServerResource(UriTemplate = "ui://execute-dql/execute-dql.html", Name = "DQL Results Viewer", MimeType = "text/html;profile=mcp-app")]
    [Description("Visualizador HTML dos resultados de execute_dql.")]
    public static string Viewer()
    {
        using var stream = typeof(DqlResultsResource).Assembly.GetManifestResourceStream("McpDynatrace.Resources.execute-dql.html")
            ?? throw new InvalidOperationException("Resource execute-dql.html não encontrado.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
