using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace McpDynatrace.Auth;

public sealed class CachedToken
{
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public string Scope { get; set; } = "";
    public string EnvironmentHost { get; set; } = "";
}

public sealed class ProtectedTokenCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly string _path;
    private readonly string _environmentHost;
    private readonly string? _legacyPath;

    public ProtectedTokenCache(string clientId, string environmentHost, string? directory = null)
    {
        _environmentHost = environmentHost;
        var dir = directory ?? DefaultDirectory();
        Directory.CreateDirectory(dir);
        RestrictDirectory(dir);
        _path = Path.Combine(dir, FileNameFor(clientId));
        _legacyPath = directory is null ? FindLegacyPath(clientId, environmentHost) : null;
    }

    public string PathUsed => _path;

    public static string DefaultDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "dynatrace-mcp");

    public static string FileNameFor(string clientId)
    {
        var prefix = clientId.Split('.', 2)[0];
        var safe = new string(prefix.Where(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        return $"token-{(string.IsNullOrWhiteSpace(safe) ? "oauth" : safe)}.json";
    }

    public CachedToken? Read()
    {
        var current = ReadFile(_path);
        if (MatchesEnvironment(current))
        {
            return current;
        }

        if (_legacyPath is null)
        {
            return null;
        }

        var legacy = ReadFile(_legacyPath);
        return MatchesEnvironment(legacy) ? legacy : null;
    }

    public void Write(CachedToken token)
    {
        token.EnvironmentHost = _environmentHost;
        var json = JsonSerializer.Serialize(token, JsonOptions);
        var payload = Protect(Utf8NoBom.GetBytes(json));
        var envelope = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["protected"] = OperatingSystem.IsWindows(),
            ["payload"] = Convert.ToBase64String(payload),
        });

        var temp = _path + ".tmp";
        File.WriteAllText(temp, envelope, Utf8NoBom);
        File.Copy(temp, _path, overwrite: true);
        File.Delete(temp);
        RestrictFile(_path);
    }

    public void Clear()
    {
        TryDelete(_path);
        if (_legacyPath is not null)
        {
            TryDelete(_legacyPath);
        }
    }

    private bool MatchesEnvironment(CachedToken? token) =>
        token is not null
        && !string.IsNullOrWhiteSpace(token.AccessToken)
        && (string.IsNullOrWhiteSpace(token.EnvironmentHost)
            || string.Equals(token.EnvironmentHost, _environmentHost, StringComparison.OrdinalIgnoreCase));

    private static CachedToken? ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var raw = File.ReadAllBytes(path);
            var text = Utf8NoBom.GetString(raw).TrimStart('\uFEFF').TrimStart();
            if (text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                if (TryReadEnvelope(doc.RootElement, out var protectedPayload, out var payload))
                {
                    var bytes = Convert.FromBase64String(payload);
                    var json = Utf8NoBom.GetString(protectedPayload ? Unprotect(bytes) : bytes);
                    return JsonSerializer.Deserialize<CachedToken>(json, JsonOptions);
                }

                return JsonSerializer.Deserialize<CachedToken>(text, JsonOptions);
            }

            var unprotected = Utf8NoBom.GetString(Unprotect(raw));
            return JsonSerializer.Deserialize<CachedToken>(unprotected, JsonOptions)
                ?? JsonSerializer.Deserialize<CachedToken>(unprotected);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Falha ao ler cache OAuth: " + ex.Message);
            return null;
        }
    }

    private static string? FindLegacyPath(string clientId, string environmentHost)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "McpDynatrace");
        if (!Directory.Exists(dir))
        {
            return null;
        }

        var key = $"{clientId}@{environmentHost}";
        var safe = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        var path = Path.Combine(dir, $"token-{safe}.bin");
        return File.Exists(path) ? path : null;
    }

    private static byte[] Protect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Protect(data, optionalEntropy: null, DataProtectionScope.CurrentUser)
            : data;

    private static byte[] Unprotect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(data, optionalEntropy: null, DataProtectionScope.CurrentUser)
            : data;

    private static void RestrictDirectory(string dir)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static void RestrictFile(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static bool TryReadEnvelope(JsonElement root, out bool protectedPayload, out string payload)
    {
        protectedPayload = false;
        payload = "";
        if (!root.TryGetProperty("payload", out var payloadElement)
            && !root.TryGetProperty("Payload", out payloadElement))
        {
            return false;
        }

        payload = payloadElement.GetString() ?? "";
        if (string.IsNullOrWhiteSpace(payload))
        {
            return false;
        }

        if (root.TryGetProperty("protected", out var protectedElement)
            || root.TryGetProperty("Protected", out protectedElement))
        {
            protectedPayload = protectedElement.ValueKind == JsonValueKind.True;
        }

        return true;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Falha ao apagar cache OAuth: " + ex.Message);
        }
    }
}
