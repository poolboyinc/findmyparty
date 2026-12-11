namespace FindMyParty.Api.Common;

public static class Links
{
    public const string BaseUrlSetting = "Public:BaseUrl";

    /// <summary>
    /// Production refuses to start without Public:BaseUrl (Public__BaseUrl in the environment): otherwise reset mails
    /// and share links would be built from the request's Host header, which the sender controls.
    /// </summary>
    public static void RequireBaseUrl(IConfiguration config, IHostEnvironment environment)
    {
        if (!environment.IsProduction()) return;
        var value = config[BaseUrlSetting];
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            throw new InvalidOperationException("Public:BaseUrl is missing or not an absolute address. Set Public__BaseUrl to the API's public address, e.g. https://api.example.com.");
    }

    /// <summary>
    /// An address the outside world can open: under Public:BaseUrl when that is set,
    /// else under the scheme and host this request came in on.
    /// </summary>
    public static string PublicUrl(HttpContext context, string path)
    {
        var configured = context.RequestServices.GetRequiredService<IConfiguration>()[BaseUrlSetting];
        var root = string.IsNullOrWhiteSpace(configured)
            ? $"{context.Request.Scheme}://{context.Request.Host}"
            : configured.TrimEnd('/');
        return $"{root}/{path.TrimStart('/')}";
    }
}
