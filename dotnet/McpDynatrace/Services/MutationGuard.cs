namespace McpDynatrace.Services;

public sealed class MutationGuard
{
    private readonly McpConfig _config;

    public MutationGuard(McpConfig config) => _config = config;

    public void EnsureAllowed(string toolName, bool confirm)
    {
        if (!_config.EnableWrites)
        {
            throw new InvalidOperationException(
                $"A ferramenta '{toolName}' altera dados no Dynatrace. Defina DT_ENABLE_WRITES=true e passe confirm=true.");
        }

        if (!confirm)
        {
            throw new InvalidOperationException($"Confirme a operação '{toolName}' passando confirm=true.");
        }
    }
}
