using System.Net;

namespace McpDynatrace.Auth;

internal static class OAuthCallbackListener
{
    public const int DefaultPort = 5344;
    public const int MaxPort = 5353;
    public const string CallbackPath = "/auth/login";

    public static string RedirectUri(int port) => $"http://localhost:{port}{CallbackPath}";

    public static HttpListener Start(out int port)
    {
        HttpListenerException? last = null;
        for (var candidate = DefaultPort; candidate <= MaxPort; candidate++)
        {
            var listener = new HttpListener();
            try
            {
                listener.Prefixes.Add($"http://localhost:{candidate}/");
                try
                {
                    listener.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                }
                catch (HttpListenerException)
                {
                    // localhost basta para o redirect_uri registrado no SSO.
                }

                listener.Start();
                port = candidate;
                return listener;
            }
            catch (HttpListenerException ex)
            {
                last = ex;
                listener.Close();
            }
        }

        throw new InvalidOperationException(
            $"Não foi possível abrir o callback OAuth nas portas {DefaultPort}-{MaxPort}. Feche o processo que ocupa a porta {DefaultPort} e tente de novo.",
            last);
    }
}
