# Publicação NuGet

PackageId: `McpDynatrace`  
Comando: `mcp-dynatrace`

```powershell
dotnet pack dotnet/McpDynatrace/McpDynatrace.csproj -c Release -o dotnet/nupkg
```

Tags `v*` publicam via Trusted Publisher (`matneves`).
