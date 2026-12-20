# McpDynatrace

[![NuGet](https://img.shields.io/nuget/v/McpDynatrace?logo=nuget&logoColor=white&label=NuGet&color=004880)](https://www.nuget.org/packages/McpDynatrace)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![MCP](https://img.shields.io/badge/MCP-stdio-111111)](https://modelcontextprotocol.io)
[![License](https://img.shields.io/github/license/SouzaMatheus-dev/mcp-dynatrace?color=blue)](https://github.com/SouzaMatheus-dev/mcp-dynatrace/blob/main/LICENSE)

Servidor MCP (Model Context Protocol) **stdio** para **Dynatrace SaaS Platform/Grail** e **Managed/Classic**.
Pacote NuGet: [`McpDynatrace`](https://www.nuget.org/packages/McpDynatrace). Comando: `mcp-dynatrace`. **25 ferramentas** + resource `ui://execute-dql/execute-dql.html`.

| Edição | Como detectar | Autenticação | Grail / DQL / Copilot |
|---|---|---|---|
| **SaaS Platform** | Host contém `.apps.dynatrace.com` (ex. `https://abc12345.apps.dynatrace.com`) | OAuth Authorization Code + PKCE (navegador). Opcional: platform token | **Sim** |
| **Managed / Classic** | Host **não** é `.apps.dynatrace.com` | **`DT_API_TOKEN` obrigatório** (não há OAuth delegado de API) | Tools de Grail/Copilot/notebook/Slack/e-mail retornam *não suportado* |

Mutações (e-mail, Slack, evento, notebook) **desligadas** por padrão. Exigem `DT_ENABLE_WRITES=true` **e** `confirm=true`.
Orçamento Grail por sessão: `DT_GRAIL_QUERY_BUDGET_GB` (padrão 1000).

Repositório: https://github.com/SouzaMatheus-dev/mcp-dynatrace

---

## Instruções para o agente de IA (leia e execute)

Se o usuário colar este README, o link do GitHub ou o pacote NuGet, configure o MCP **sem inventar environment**.

1. Confirme `dotnet --version` ≥ 8. Sem SDK: instalar [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).
2. Instale:
   ```powershell
   dotnet tool install --global McpDynatrace
   ```
   Se já existir: `dotnet tool update --global McpDynatrace`
3. **Pergunte ao usuário**:
   - `DT_ENVIRONMENT` — URL HTTPS (**obrigatória**). SaaS: `https://{id}.apps.dynatrace.com`. Managed: URL do cluster.
   - SaaS ou Managed/Classic?
   - SaaS: `DT_OAUTH_CLIENT_ID` da empresa (opcional; default público `dt0s12.local-dt-mcp-server`)
   - Managed: `DT_API_TOKEN` (`dt0c01...`) e hostname em `DT_ALLOW_HOSTS`
4. **Não ligue writes** (`DT_ENABLE_WRITES`) a menos que o usuário peça e-mail/Slack/notebook/evento.
5. Grave o JSON no arquivo do cliente (seção abaixo).
6. Peça para **reiniciar** o cliente MCP.
7. Valide com `get_environment_info`. SaaS: o **navegador abre** o SSO na primeira chamada.
8. Incidente: **`investigate_problem`** (`problemId` tipo `P-123` ou id interno). Logs sem DQL: `fetch_logs`. DQL livre: `generate_dql_from_natural_language` → `execute_dql`.

Transport: **stdio**. Logs em **stderr**. Tokens OAuth em `%USERPROFILE%\.config\dynatrace-mcp\token-dt0s12.json` (DPAPI no Windows), nunca em stdout.

---

## Requisitos

- Windows (cache OAuth protegido)
- .NET **8+** (global tool) ou **10+** (`dnx`)
- SaaS: usuário com permissões Grail/Davis conforme a tool
- Managed: token de API Classic com scopes de problems/entities/metrics

---

## Instalação

### Global tool (.NET 8+) — recomendado

```powershell
dotnet tool install --global McpDynatrace
dotnet tool update --global McpDynatrace
where.exe mcp-dynatrace
```

Executável: `%USERPROFILE%\.dotnet\tools\mcp-dynatrace.exe` (precisa estar no `PATH`).

### dotnet dnx (.NET 10+ SDK)

```json
{
  "mcpServers": {
    "dynatrace": {
      "command": "dotnet",
      "args": ["dnx", "McpDynatrace", "--yes", "--source", "https://api.nuget.org/v3/index.json"],
      "env": {
        "DT_ENVIRONMENT": "https://abc12345.apps.dynatrace.com",
        "DT_ENABLE_WRITES": "false",
        "DT_GRAIL_QUERY_BUDGET_GB": "100"
      }
    }
  }
}
```

---

## Arquivos de configuração por cliente

| Cliente | Arquivo |
|---|---|
| **Cursor** | `%USERPROFILE%\.cursor\mcp.json` |
| **Gemini CLI** | `%USERPROFILE%\.gemini\settings.json` |
| **Claude Desktop** | `%APPDATA%\Claude\claude_desktop_config.json` |
| **VS Code** | `.vscode/mcp.json` (`servers` em vez de `mcpServers`) |

### Cursor / Gemini / Claude — SaaS + SSO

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

Troque `abc12345` pelo id real do ambiente (a UI SaaS usa `*.apps.dynatrace.com`).

### VS Code

```json
{
  "servers": {
    "dynatrace": {
      "type": "stdio",
      "command": "mcp-dynatrace",
      "env": {
        "DT_ENVIRONMENT": "https://abc12345.apps.dynatrace.com",
        "DT_ENABLE_WRITES": "false"
      }
    }
  }
}
```

### Managed / Classic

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

`DT_ENVIRONMENT` **tem** que ser HTTPS absoluto.

### Ligar mutações (só se o usuário pedir)

```json
"DT_ENABLE_WRITES": "true"
```

Nas tools `create_dynatrace_notebook`, `send_email`, `send_event`, `send_slack_message` passe também `confirm=true`.

---

## Variáveis de ambiente

| Variável | Obrigatória | Padrão | Uso |
|---|---|---|---|
| `DT_ENVIRONMENT` | **sim** | — | URL HTTPS do ambiente |
| `DT_OAUTH_CLIENT_ID` | SaaS rec. | `dt0s12.local-dt-mcp-server` | OAuth PKCE da org. Alias: `OAUTH_CLIENT_ID` |
| `DT_OAUTH_CLIENT_SECRET` | client credentials | — | Só client confidencial. Alias: `OAUTH_CLIENT_SECRET` |
| `DT_PLATFORM_TOKEN` | não | — | Token de plataforma SaaS (`dt0s16...`) |
| `DT_API_TOKEN` | Managed **sim** | — | Token Classic `dt0c01...`. Alias: `DT_API_TOKEN_SECRET` |
| `DT_SSO_URL` | não | descoberta | Override do SSO |
| `DT_AUTH_MODE` | não | `auto` | `auto`, `oauth`/`sso`, `client`, `platform`, `api` |
| `DT_EDITION` | não | detecta pelo host | `managed` / `classic` força Classic |
| `DT_CLASSIC_ENVIRONMENT` | SaaS opcional | deriva `.live.dynatrace.com` | URL Classic explícita |
| `DT_ENABLE_WRITES` | não | `false` | Libera notebook/e-mail/Slack/evento |
| `DT_GRAIL_QUERY_BUDGET_GB` | não | `1000` | Teto de GB varridos na sessão |
| `DT_TIMEOUT_SECONDS` | não | `60` | Timeout HTTP (DQL poll incluso) |
| `DT_MAX_RESPONSE_BYTES` | não | `4194304` | Truncamento |
| `DT_MAX_RESULT_RECORDS` | não | `1000` | Teto DQL |
| `DT_MAX_RESULT_BYTES` | não | `4194304` | Teto DQL |
| `SLACK_CONNECTION_ID` | Slack | `fake-slack-connection-id` | Conexão do app Slack na Platform |
| `DT_ALLOW_HOSTS` | Managed rec. | `*.dynatrace.com` | Hosts extras, vírgula |
| `HTTPS_PROXY` / `HTTP_PROXY` | não | proxy do sistema | Proxy HTTP(S) do processo. `NO_PROXY` exclui hosts |

`auto`: platform token se definido; senão API token no Classic; senão client credentials se id+secret; senão OAuth interativo no SaaS; Classic sem token **falha**.

API Classic no SaaS é derivada: `https://{id}.apps.dynatrace.com` → `https://{id}.live.dynatrace.com`.

---

## OAuth corporativo (SaaS)

1. Account Management → OAuth clients  
2. Grant: **Authorization Code + PKCE**  
3. Redirect: `http://localhost:5344/auth/login` (porta fixa; se 5344 estiver ocupada, o MCP tenta 5345–5353)  
4. Scopes úteis: `app-engine:apps:run`, `storage:buckets:read`, `storage:logs:read`, `storage:spans:read`, `storage:events:read`, `storage:entities:read`, `storage:metrics:read`, `davis-copilot:*`, `davis:analyzers:*`, `document:documents:*`, `email:emails:send` (só se for enviar e-mail)  
5. `DT_OAUTH_CLIENT_ID` = id do client (`dt0s02...` / `dt0s12...`)  
6. Secret **só** se o client for confidencial (`DT_OAUTH_CLIENT_SECRET`)

Sem client da empresa, o MCP usa `dt0s12.local-dt-mcp-server` (público, interativo).

O `HttpClient` usa o proxy do sistema e as variáveis `HTTPS_PROXY` / `HTTP_PROXY` / `NO_PROXY`.

Logout: apague `%USERPROFILE%\.config\dynatrace-mcp\`.

---

## Como o agente deve usar as ferramentas

1. `get_environment_info` — confirma edição e auth.  
2. Problemas: `list_problems` → **`investigate_problem`** (detalhe + entidades + logs no SaaS). `get_problem_details` se só quiser o JSON do problema.  
3. Entidade: `find_entity_by_name` ou `get_entity_by_id` (`SERVICE-...`, `HOST-...`).  
4. Logs: `fetch_logs` (`query` texto livre, `from` default `-2h`). Não escreva DQL se o atalho servir.  
5. Métricas: `fetch_metrics` (`metric` ex. `builtin:host.cpu.usage`).  
6. Padrões de log: `extract_log_patterns`.  
7. DQL avançado: `generate_dql_from_natural_language` → `verify_dql` → `execute_dql`. Resource visual: `ui://execute-dql/execute-dql.html`.  
8. Notebook/dashboard existente: `search_documents`.  
9. Exceções em spans: `list_exceptions`.  
10. Orçamento Grail estourou: `reset_grail_budget` (só zera o contador da sessão MCP).  
11. Classic: use `list_problems`, `get_problem_details`, `get_entity_by_id`, `find_entity_by_name`, `list_vulnerabilities`, `get_kubernetes_events`, `fetch_metrics`, `send_event`. O resto de Platform deve falhar com mensagem clara — não invente paridade.

Writes: só com flag + `confirm=true`.

---

## Catálogo (25) + resource

### Observabilidade (todas as edições, salvo nota)

| Tool | Faz |
|---|---|
| `get_environment_info` | URL, edição, auth |
| `list_problems` | Problemas Davis (API v2) |
| `get_problem_details` | Um problema (`P-…` ou id) |
| `investigate_problem` | Problema + entidades + logs recentes (logs = SaaS) |
| `list_vulnerabilities` | `securityProblems` |
| `get_kubernetes_events` | Eventos K8s |
| `find_entity_by_name` | Busca entidade (DQL no SaaS, API v2 no Classic) |
| `get_entity_by_id` | Entidade por ID |

### Grail / DQL (SaaS)

`verify_dql`, `execute_dql`, `generate_dql_from_natural_language`, `explain_dql_in_natural_language`, `list_exceptions`, `fetch_logs`, `fetch_metrics` (Classic usa Metrics API v2), `extract_log_patterns`, `reset_grail_budget`

Resource: `ui://execute-dql/execute-dql.html` — visualizador HTML dos resultados DQL.

### Documentos / inteligência (SaaS)

`search_documents`, `chat_with_davis_copilot`, `list_davis_analyzers`, `execute_davis_analyzer`

### Mutação (`DT_ENABLE_WRITES=true` + `confirm=true`)

`create_dynatrace_notebook` (`content` JSON `[{"type":"markdown"|"dql","text":"..."}]`), `send_email` (máx. 10 destinatários), `send_event`, `send_slack_message`

---

## Prompts que o usuário pode colar

- “O que quebrou nas últimas 2 horas? Abre o problema mais grave.”
- “Investiga o P-2301 e resume logs e serviços afetados.”
- “Logs da API de pagamento contendo timeout, última hora.” (`fetch_logs`)
- “CPU média dos hosts nas últimas 2h.” (`fetch_metrics`)
- “Gera e executa DQL: top 10 exceções em spans hoje.”
- “Ache o notebook/dashboard de checkout.” (`search_documents`)

---

## Troubleshooting

| Sintoma | O que fazer |
|---|---|
| `Defina DT_ENVIRONMENT` | Falta env no JSON |
| `deve ser uma URL HTTPS` | Inclua `https://` |
| Managed pede `DT_API_TOKEN` | Classic não tem SSO de API |
| `Host não autorizado` | `DT_ALLOW_HOSTS=dynatrace.empresa.local` |
| Tool Platform no Classic | Esperado; use Environment API |
| Orçamento Grail | `reset_grail_budget` ou suba `DT_GRAIL_QUERY_BUDGET_GB` |
| Write bloqueada | `DT_ENABLE_WRITES=true` e `confirm=true` |
| Browser não abre | Conferir PATH; firewall localhost do PKCE |
| `HTTP 400` / `Invalid OAuth2 Request` | Redirect tem de ser `http://localhost:5344/auth/login` (fallback 5345–5353) |
| Falha de rede no SSO ou na API | Defina `HTTPS_PROXY` e `HTTP_PROXY` no ambiente do processo MCP |
| Token velho | Apague `%USERPROFILE%\.config\dynatrace-mcp\` |
| `command not found` | Reinstale a tool e reabra o terminal |

Testes locais (sem SSO): no clone, `.\scripts\test-local.ps1`.

---

## Segurança

- TLS + allowlist anti-SSRF  
- PKCE; sem secret no pacote NuGet  
- Redação de tokens nas respostas  
- DQL: timeout, poll, cancel, teto de bytes/GB  
- Mutação explícita  

---

## Pacotes relacionados

- Azure DevOps (SSO Entra / Windows): https://github.com/SouzaMatheus-dev/mcp-azuredevops — NuGet `McpAzureDevOps`  
- SQL Server (Windows auth, leitura): https://github.com/SouzaMatheus-dev/mcp-sqlserver — NuGet `McpSqlServer`

## Licença

MIT
