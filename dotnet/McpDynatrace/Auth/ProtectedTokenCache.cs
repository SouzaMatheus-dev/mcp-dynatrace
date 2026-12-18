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
}

public sealed class ProtectedTokenCache
{
    private readonly string _path;

    public ProtectedTokenCache(string key)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "McpDynatrace");
        Directory.CreateDirectory(dir);
        var safe = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        _path = Path.Combine(dir, $"token-{safe}.bin");
    }

    public CachedToken? Read()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        var protectedBytes = File.ReadAllBytes(_path);
        var json = Encoding.UTF8.GetString(Unprotect(protectedBytes));
        return JsonSerializer.Deserialize<CachedToken>(json);
    }

    public void Write(CachedToken token)
    {
        var json = JsonSerializer.Serialize(token);
        File.WriteAllBytes(_path, Protect(Encoding.UTF8.GetBytes(json)));
    }

    public void Clear()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }

    private static byte[] Protect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Protect(data, optionalEntropy: null, DataProtectionScope.CurrentUser)
            : data;

    private static byte[] Unprotect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(data, optionalEntropy: null, DataProtectionScope.CurrentUser)
            : data;
}
