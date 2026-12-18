# McpDynatrace

Servidor MCP corporativo para Dynatrace com SSO OAuth PKCE (SaaS) e API token (Managed/Classic).

```powershell
dotnet tool install --global McpDynatrace
```

```json
{
  "mcpServers": {
    "dynatrace": {
      "command": "mcp-dynatrace",
      "env": {
        "DT_ENVIRONMENT": "https://abc12345.apps.dynatrace.com",
        "DT_ENABLE_WRITES": "false"
      }
    }
  }
}
```

25 ferramentas + visualizador DQL. Mutações desligadas por padrão.

Repositório: https://github.com/SouzaMatheus-dev/mcp-dynatrace
