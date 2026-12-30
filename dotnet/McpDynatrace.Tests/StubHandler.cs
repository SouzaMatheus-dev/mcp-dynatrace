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

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        LastRequest = request;
        LastBody = request.Content is null ? null : request.Content.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
        Requests.Add((request.Method.Method, request.RequestUri?.ToString() ?? string.Empty));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Response, Encoding.UTF8, "application/json"),
        });
    }
}

internal sealed class FakeTokenProvider : McpDynatrace.Auth.ITokenProvider
{
    public string Mode => "test";

    public Task<McpDynatrace.Auth.AuthHeader> GetAuthorizationAsync(IReadOnlyList<string> scopes, CancellationToken cancellationToken) =>
        Task.FromResult(new McpDynatrace.Auth.AuthHeader("Bearer", "test-token"));
}
