using System.Net;
using McpDynatrace.Auth;
using McpDynatrace.Services;
using Xunit;

namespace McpDynatrace.Tests;

public sealed class AuthTests
{
    [Fact]
    public void Redirect_padrao_usa_porta_5344()
    {
        Assert.Equal(5344, OAuthCallbackListener.DefaultPort);
        Assert.Equal(5353, OAuthCallbackListener.MaxPort);
        Assert.Equal("http://localhost:5344/auth/login", OAuthCallbackListener.RedirectUri(5344));
    }

    [Fact]
    public async Task Listener_oauth_usa_porta_fixa_ou_fallback_sequencial()
    {
        using var listener = OAuthCallbackListener.Start(out var port);
        Assert.InRange(port, OAuthCallbackListener.DefaultPort, OAuthCallbackListener.MaxPort);
        Assert.Equal($"http://localhost:{port}/auth/login", OAuthCallbackListener.RedirectUri(port));
        Assert.True(listener.IsListening);

        var pending = listener.GetContextAsync();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var responseTask = client.GetAsync(OAuthCallbackListener.RedirectUri(port) + "?code=abc&state=xyz");
        var context = await pending;
        Assert.Equal("/auth/login", context.Request.Url!.AbsolutePath);
        Assert.Contains("code=abc", context.Request.Url.Query);
        var buffer = "ok"u8.ToArray();
        await context.Response.OutputStream.WriteAsync(buffer);
        context.Response.Close();
        Assert.Equal(System.Net.HttpStatusCode.OK, (await responseTask).StatusCode);
    }

    [Fact]
    public void Cache_persiste_jwt_grande_e_reusa_arquivo()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mcp-dynatrace-auth-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new ProtectedTokenCache("dt0s12.local-dt-mcp-server", "abc12345.apps.dynatrace.com", dir);
            Assert.Equal("token-dt0s12.json", Path.GetFileName(cache.PathUsed));

            var jwt = new string('a', 3600);
            cache.Write(new CachedToken
            {
                AccessToken = jwt,
                RefreshToken = "refresh-" + new string('b', 200),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                Scope = "storage:logs:read",
            });

            Assert.True(File.Exists(cache.PathUsed));
            var reused = new ProtectedTokenCache("dt0s12.local-dt-mcp-server", "abc12345.apps.dynatrace.com", dir).Read();
            Assert.NotNull(reused);
            Assert.Equal(jwt, reused!.AccessToken);
            Assert.True(reused.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(2));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Cache_ignora_token_de_outro_ambiente()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mcp-dynatrace-auth-" + Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new ProtectedTokenCache("dt0s12.local-dt-mcp-server", "aaa.apps.dynatrace.com", dir);
            writer.Write(new CachedToken
            {
                AccessToken = "token-aaa",
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            });

            var same = new ProtectedTokenCache("dt0s12.local-dt-mcp-server", "aaa.apps.dynatrace.com", dir).Read();
            Assert.Equal("token-aaa", same!.AccessToken);

            var other = new ProtectedTokenCache("dt0s12.local-dt-mcp-server", "bbb.apps.dynatrace.com", dir).Read();
            Assert.Null(other);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public void Http_handler_usa_proxy_do_sistema()
    {
        using var handler = HttpClientFactory.CreateHandler(allowAutoRedirect: false);
        Assert.True(handler.UseProxy);
        Assert.Same(HttpClient.DefaultProxy, handler.Proxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(CredentialCache.DefaultCredentials, handler.DefaultProxyCredentials);
    }
}
