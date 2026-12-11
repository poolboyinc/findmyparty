using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Mvc;

namespace FindMyParty.Api.Common;

/// <summary>
/// The small web page behind a shared link (/p, /v, /r, /g, /i, /reset). Chat apps read its Open Graph tags
/// for the preview; a phone that opens it is sent on to the app.
/// </summary>
public class SharePage(IConfiguration config)
{
    private static readonly HtmlEncoder Html = HtmlEncoder.Default;

    private const string Style =
        "html,body{height:100%;margin:0}" +
        "body{background:#07060d;color:#f4f2fa;font:16px/1.45 -apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;" +
        "display:flex;align-items:center;justify-content:center;text-align:center}" +
        "main{max-width:22rem;padding:2rem}" +
        "h1{font-size:1.5rem;line-height:1.2;margin:0 0 .5rem}" +
        "p{margin:0 0 1.75rem;color:#a9a4bd}" +
        "a{color:#f4f2fa}" +
        ".open{display:block;background:#f4f2fa;color:#07060d;text-decoration:none;font-weight:600;padding:.85rem 1rem;border-radius:.75rem}" +
        ".store{display:inline-block;margin-top:1rem;font-size:.9rem}";

    /// <summary>Long text (the legal pages): left-aligned, readable width, the same colours.</summary>
    private const string DocumentStyle =
        "body{margin:0;background:#07060d;color:#f4f2fa;font:16px/1.6 -apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif}" +
        "main{max-width:42rem;margin:0 auto;padding:2.5rem 1.25rem 4rem}" +
        "h1{font-size:1.75rem;line-height:1.2;margin:0 0 .5rem}" +
        "h2{font-size:1.2rem;margin:2rem 0 .5rem}" +
        "h3{font-size:1rem;margin:1.5rem 0 .25rem}" +
        "p,li{color:#d6d2e4}" +
        "ul,ol{padding-left:1.25rem}" +
        "a{color:#f4f2fa}" +
        "nav{margin-top:3rem;font-size:.9rem;color:#a9a4bd}" +
        "nav a{margin-right:1rem}";

    /// <summary>
    /// The one script any page runs: opens the app at the "Open in FindMyParty" link's address. The same text on every
    /// page, so the Content-Security-Policy can allow exactly it by its hash and nothing else.
    /// </summary>
    private const string RedirectScript = "location.replace(document.querySelector('a.open').href);";

    private static string Sha256(string text) => "'sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text))) + "'";

    /// <summary>
    /// The policy every HTML page is sent with: nothing loads but the page's own inline style and redirect script (by
    /// hash), images from https, and nobody may frame it.
    /// </summary>
    public static readonly string ContentSecurityPolicy =
        $"default-src 'none'; style-src {Sha256(Style)} {Sha256(DocumentStyle)}; script-src {Sha256(RedirectScript)}; img-src https: data:; " +
        "base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    /// <summary>The address that opens this path in the app, e.g. findmypartymobileapp://party/{id}.</summary>
    public string AppUrl(string appPath)
    {
        var scheme = config["App:Scheme"] is { Length: > 0 } s ? s : "findmypartymobileapp";
        return $"{scheme}://{appPath.TrimStart('/')}";
    }

    /// <summary>
    /// The page as HTML. `imageUrl` must be absolute (see Links.PublicUrl) or null for no preview image;
    /// `appPath` is the route inside the app, without the scheme.
    /// </summary>
    public string Render(string title, string description, string? imageUrl, string appPath)
    {
        var appUrl = AppUrl(appPath);
        var store = config["Share:AppStoreUrl"];
        var image = string.IsNullOrWhiteSpace(imageUrl)
            ? ""
            : $"<meta property=\"og:image\" content=\"{Html.Encode(imageUrl)}\">\n<meta name=\"twitter:card\" content=\"summary_large_image\">\n";
        var storeLink = string.IsNullOrWhiteSpace(store)
            ? ""
            : $"\n<a class=\"store\" href=\"{Html.Encode(store)}\">Get FindMyParty</a>";
        var text = string.IsNullOrWhiteSpace(description) ? "" : $"\n<p>{Html.Encode(description)}</p>";

        return $"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{Html.Encode(title)}</title>
            <meta property="og:type" content="website">
            <meta property="og:site_name" content="FindMyParty">
            <meta property="og:title" content="{Html.Encode(title)}">
            <meta property="og:description" content="{Html.Encode(description)}">
            {image}<style>{Style}</style>
            </head>
            <body>
            <main>
            <h1>{Html.Encode(title)}</h1>{text}
            <a class="open" href="{Html.Encode(appUrl)}">Open in FindMyParty</a>{storeLink}
            </main>
            <script>{RedirectScript}</script>
            </body>
            </html>
            """;
    }

    /// <summary>The plain page for a link that leads nowhere (send it with status 404).</summary>
    public string NotFound() => $"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Not found</title>
        <style>{Style}</style>
        </head>
        <body>
        <main>
        <h1>This link does not lead anywhere.</h1>
        <p>It may have been removed.</p>
        </main>
        </body>
        </html>
        """;

    /// <summary>A page of text (the legal pages): `bodyHtml` is trusted markup made by the server, never user input.</summary>
    public string Document(string title, string bodyHtml) => $"""
        <!doctype html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{Html.Encode(title)} · FindMyParty</title>
        <meta property="og:site_name" content="FindMyParty">
        <meta property="og:title" content="{Html.Encode(title)}">
        <style>{DocumentStyle}</style>
        </head>
        <body>
        <main>
        {bodyHtml}
        <nav><a href="/privacy">Privacy Policy</a><a href="/terms">Terms of Use</a><a href="/support">Support</a></nav>
        </main>
        </body>
        </html>
        """;

    /// <summary>Wraps a rendered page for a controller: `return SharePage.Result(share.Render(...));`. Adds the security headers.</summary>
    public static ContentResult Result(string html, int status = StatusCodes.Status200OK) =>
        new HtmlPageResult { Content = html, ContentType = "text/html; charset=utf-8", StatusCode = status };

    /// <summary>A server-rendered page with its security headers: no sniffing, no framing, only its own style and script.</summary>
    private sealed class HtmlPageResult : ContentResult
    {
        public override Task ExecuteResultAsync(ActionContext context)
        {
            var headers = context.HttpContext.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Content-Security-Policy"] = ContentSecurityPolicy;
            headers["X-Frame-Options"] = "DENY";
            if (!headers.ContainsKey("Referrer-Policy")) headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            return base.ExecuteResultAsync(context);
        }
    }
}
