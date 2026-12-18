# MCP-Dynatrace

[![NuGet](https://img.shields.io/nuget/v/McpDynatrace?logo=nuget&logoColor=white&label=NuGet&color=004880)](https://www.nuget.org/packages/McpDynatrace)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![MCP](https://img.shields.io/badge/MCP-1.4-111111)](https://modelcontextprotocol.io)
[![License](https://img.shields.io/github/license/SouzaMatheus-dev/mcp-dynatrace?color=blue)](LICENSE)

Servidor MCP corporativo para **Dynatrace SaaS Platform/Grail** e **Managed/Classic**.

- SaaS: SSO OAuth Authorization Code + PKCE (navegador)
- Managed/Classic: `DT_API_TOKEN` (a API Classic não oferece OAuth delegado)
- **25 ferramentas** + resource `ui://execute-dql/execute-dql.html`
- Mutações desligadas por padrão
- Orçamento Grail por sessão (`DT_GRAIL_QUERY_BUDGET_GB`)

## Pacote NuGet

```powershell
dotnet tool install --global McpDynatrace
```

.NET 10: `dotnet dnx McpDynatrace --yes`

## Início rápido (SaaS + SSO)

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

Na primeira chamada o navegador abre o login SSO. Tokens ficam protegidos em `%LOCALAPPDATA%\McpDynatrace\`.

## Managed / Classic

```json
{
  "mcpServers": {
    "dynatrace-managed": {
      "command": "mcp-dynatrace",
      "env": {
        "DT_ENVIRONMENT": "https://dynatrace.empresa.local",
        "DT_API_TOKEN": "dt0c01.xxxxx",
        "DT_ALLOW_HOSTS": "dynatrace.empresa.local",
        "DT_ENABLE_WRITES": "false"
      }
    }
  }
}
```

Ferramentas Grail/DQL/Copilot/notebooks/Slack/e-mail retornam *não suportado* no Classic.

## Variáveis

| Variável | Padrão | Descrição |
|---|---|---|
| `DT_ENVIRONMENT` | — | URL HTTPS do ambiente |
| `DT_OAUTH_CLIENT_ID` | `dt0s12.local-dt-mcp-server` | Client OAuth da organização (recomendado) |
| `DT_OAUTH_CLIENT_SECRET` | — | Só para client credentials |
| `DT_PLATFORM_TOKEN` | — | Token de plataforma (SaaS) |
| `DT_API_TOKEN` | — | Token Classic/Managed |
| `DT_SSO_URL` | descoberta automática | SSO override |
| `DT_ENABLE_WRITES` | `false` | Libera e-mail, Slack, eventos, notebooks |
| `DT_GRAIL_QUERY_BUDGET_GB` | `1000` | Teto de GB varridos na sessão |
| `SLACK_CONNECTION_ID` | — | Conexão Slack da Platform |
| `DT_ALLOW_HOSTS` | — | Hosts extras (Managed) |

## Garantia local (sem SSO e sem tenant)

A suíte dispara as **25 ferramentas** e carrega o resource `ui://execute-dql/execute-dql.html` contra HTTP simulado. Não abre navegador e não fala com o Grail.

```powershell
.\scripts\test-local.ps1
```

Isso cobre caminho REST, DQL imediato (sem poll de 60s), mutações bloqueadas sem `DT_ENABLE_WRITES` e o viewer HTML. Não substitui um smoke no ambiente real.

## Segurança

- Não embarque client secret no pacote NuGet
- Registre um OAuth client corporativo e defina `DT_OAUTH_CLIENT_ID`
- Tokens no DPAPI do usuário Windows
- Allowlist TLS + anti-SSRF
- DQL com timeout, poll, cancel e teto de bytes
- Mutações exigem `confirm=true`

## Documentação

- [Instalação](docs/instalacao.md)
- [Configuração MCP](docs/configuracao-mcp.md)
- [Ferramentas](docs/ferramentas.md)
- [Publicação NuGet](docs/publicacao-nuget.md)

## Licença

MIT
