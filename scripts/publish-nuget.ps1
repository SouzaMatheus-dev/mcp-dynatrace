param(
    [Parameter(Mandatory = $true)]
    [string]$ApiKey,
    [string]$Version = "0.1.3"
)

$ErrorActionPreference = "Stop"
dotnet pack dotnet/McpDynatrace/McpDynatrace.csproj -c Release -o dotnet/nupkg /p:Version=$Version
dotnet nuget push "dotnet/nupkg/McpDynatrace.$Version.nupkg" --source https://api.nuget.org/v3/index.json --api-key $ApiKey --skip-duplicate
