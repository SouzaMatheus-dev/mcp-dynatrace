using System.Net;
using System.Text;

namespace McpDynatrace.Tests;

internal sealed class StubHandler : HttpMessageHandler
{
    public HttpRequestMessage? LastRequest { get; private set; }

    public string? LastBody { get; private set; }

    public string Response { get; set; } = """{"ok":true}""";

    public int Calls { get; private set; }

    public List<(string Method, string Url)> Requests { get; } = [];

    public HashSet<string> ForbiddenPathFragments { get; } = new(StringComparer.OrdinalIgnoreCase);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        LastRequest = request;
        LastBody = request.Content is null ? null : request.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
        var url = request.RequestUri?.ToString() ?? string.Empty;
        Requests.Add((request.Method.Method, url));
        var forbidden = ForbiddenPathFragments.Any(fragment => url.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(new HttpResponseMessage(forbidden ? HttpStatusCode.Forbidden : HttpStatusCode.OK)
        {
            Content = new StringContent(forbidden ? """{"error":"forbidden"}""" : Response, Encoding.UTF8, "application/json"),
        });
    }
}

internal sealed class FakeTokenProvider : McpDynatrace.Auth.ITokenProvider
{
    public string Mode => "test";

    public Task<McpDynatrace.Auth.AuthHeader> GetAuthorizationAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken) =>
        Task.FromResult(new McpDynatrace.Auth.AuthHeader("Bearer", "test-token"));
}
