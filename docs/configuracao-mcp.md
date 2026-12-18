# Configuração MCP

A fonte canônica (instalação, env, JSON por cliente, catálogo e troubleshooting) é o [README da raiz](../README.md). Use esse arquivo se um modelo for configurar o MCP só com o link do GitHub ou do NuGet.

## Cursor / Gemini / Claude

Cursor: `%USERPROFILE%\.cursor\mcp.json`  
Gemini CLI: `%USERPROFILE%\.gemini\settings.json`  
Claude Desktop: `%APPDATA%\Claude\claude_desktop_config.json`

```json
{
  "mcpServers": {
    "dynatrace": {
      "command": "mcp-dynatrace",
      "env": {
        "DT_ENVIRONMENT": "https://abc12345.apps.dynatrace.com",
        "DT_ENABLE_WRITES": "false",
        "DT_GRAIL_QUERY_BUDGET_GB": "100"
      }
    }
  }
}
```

## VS Code

Arquivo: `.vscode/mcp.json` — use `servers` em vez de `mcpServers` e `"type": "stdio"`.

Exemplos em [`examples/`](examples/).
