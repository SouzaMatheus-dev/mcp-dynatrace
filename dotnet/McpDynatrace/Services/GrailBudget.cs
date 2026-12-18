namespace McpDynatrace.Services;

public sealed class GrailBudget
{
    private readonly object _gate = new();
    private readonly double _limitGb;
    private long _bytesScanned;

    public GrailBudget(McpConfig config)
    {
        _limitGb = config.GrailBudgetGb;
    }

    public void EnsureAvailable()
    {
        if (_limitGb < 0)
        {
            return;
        }

        lock (_gate)
        {
            if (UsedGb >= _limitGb)
            {
                throw new InvalidOperationException(
                    $"Orçamento Grail excedido ({UsedGb:F2} GB de {_limitGb:F2} GB). Reinicie a sessão ou use reset_grail_budget.");
            }
        }
    }

    public string Add(long bytes)
    {
        lock (_gate)
        {
            _bytesScanned += Math.Max(0, bytes);
            var used = UsedGb;
            if (_limitGb >= 0 && used >= _limitGb * 0.8)
            {
                return $"Aviso: consumo Grail em {used:F2} GB de {_limitGb:F2} GB.";
            }
        }

        return string.Empty;
    }

    public void Reset()
    {
        lock (_gate)
        {
            _bytesScanned = 0;
        }
    }

    public double UsedGb
    {
        get
        {
            lock (_gate)
            {
                return _bytesScanned / 1_000_000_000d;
            }
        }
    }

    public object Snapshot() => new { usedGb = UsedGb, limitGb = _limitGb, bytesScanned = _bytesScanned };
}
