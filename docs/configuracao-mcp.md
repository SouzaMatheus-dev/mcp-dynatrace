# Configuração MCP

Arquivo Cursor: `%USERPROFILE%\.cursor\mcp.json`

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

Exemplos em [`examples/`](examples/).
