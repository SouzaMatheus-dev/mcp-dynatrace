# Instalação

Passo a passo completo (incluindo instruções para o modelo configurar sozinho): [README da raiz](../README.md).

```powershell
dotnet tool install --global McpDynatrace
```

Comando: `mcp-dynatrace`

## OAuth corporativo (SaaS)

1. Account Management → OAuth clients
2. Grant type: Authorization Code + PKCE
3. Redirect: `http://localhost:5344/auth/login` (fallback sequencial 5345–5353 se a porta estiver ocupada)
4. Scopes mínimos: `app-engine:apps:run`, `storage:buckets:read`, `storage:logs:read`, `storage:spans:read`, `storage:events:read`, `storage:entities:read`, `davis-copilot:*`, `davis:analyzers:*`, `document:documents:*`
5. Defina `DT_OAUTH_CLIENT_ID` (e secret só se o client for confidencial)

Sem client da empresa, o MCP usa o client público `dt0s12.local-dt-mcp-server` para o fluxo interativo.

## Testes locais (sem SSO)

```powershell
.\scripts\test-local.ps1
```

Exercita as 25 ferramentas e o viewer DQL contra HTTP simulado. Não precisa de ambiente Dynatrace nem de OAuth.

## Limpar cache SSO

Apague `%USERPROFILE%\.config\dynatrace-mcp\`.
