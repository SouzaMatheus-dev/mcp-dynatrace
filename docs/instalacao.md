# Instalação

```powershell
dotnet tool install --global McpDynatrace
```

Comando: `mcp-dynatrace`

## OAuth corporativo (SaaS)

1. Account Management → OAuth clients
2. Grant type: Authorization Code + PKCE
3. Redirect: `http://localhost:<porta>/auth/login` (porta dinâmica)
4. Scopes mínimos: `app-engine:apps:run`, `storage:buckets:read`, `storage:logs:read`, `storage:spans:read`, `storage:events:read`, `storage:entities:read`, `davis-copilot:*`, `davis:analyzers:*`, `document:documents:*`
5. Defina `DT_OAUTH_CLIENT_ID` (e secret só se o client for confidencial)

Sem client da empresa, o MCP usa o client público `dt0s12.local-dt-mcp-server` para o fluxo interativo.

## Limpar cache SSO

Apague `%LOCALAPPDATA%\McpDynatrace\`.
