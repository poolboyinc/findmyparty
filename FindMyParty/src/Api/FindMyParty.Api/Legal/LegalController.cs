using FindMyParty.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace FindMyParty.Api.Legal;

/// <summary>
/// The pages App Store Connect links to: /privacy, /terms and /support. Anyone can open them; same look as the share pages.
/// Contact address from Legal:ContactEmail (default support@findmyparty.app), operator name from Legal:OperatorName.
/// </summary>
[ApiController]
public class LegalController(SharePage share, IConfiguration config) : ControllerBase
{
    public const string DefaultContactEmail = "support@findmyparty.app";
    public const string DefaultOperator = "FindMyParty";

    private string Contact => config["Legal:ContactEmail"] is { Length: > 0 } email ? email : DefaultContactEmail;
    private string Operator => config["Legal:OperatorName"] is { Length: > 0 } name ? name : DefaultOperator;

    [HttpGet("/privacy")]
    public IActionResult Privacy() => Page("Privacy Policy", LegalText.PrivacyHtml(Contact, Operator));

    [HttpGet("/terms")]
    public IActionResult Terms() => Page("Terms of Use", LegalText.TermsHtml(Contact, Operator));

    [HttpGet("/support")]
    public IActionResult Support() => Page("Support", LegalText.SupportHtml(Contact, Operator));

    private ContentResult Page(string title, string body)
    {
        Response.Headers.CacheControl = "public, max-age=3600";
        return SharePage.Result(share.Document(title, body));
    }
}
