$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

dotnet restore dotnet/McpDynatrace.Tests/McpDynatrace.Tests.csproj --configfile nuget.config
if ($LASTEXITCODE -ne 0) { throw "dotnet restore falhou." }

dotnet test dotnet/McpDynatrace.Tests/McpDynatrace.Tests.csproj -c Release --no-restore --verbosity minimal
if ($LASTEXITCODE -ne 0) { throw "Testes locais do Dynatrace falharam." }

Write-Host "OK: 18 ferramentas + resource DQL exercitados localmente contra HTTP simulado (sem SSO)."
