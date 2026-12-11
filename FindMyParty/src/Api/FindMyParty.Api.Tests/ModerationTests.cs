using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Friends;
using FindMyParty.Api.Parties;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>What App Review asks of an app with people and content in it: report, block, a filter, the admins told, legal pages.</summary>
[Collection("api")]
public class ModerationTests(TestApp app)
{
    private static Task<HttpResponseMessage> ReportContentAsync(Actor me, string kind, Guid targetId, string reason = "offensive", string? note = null) =>
        me.Http.PostAsJsonAsync("/api/reports/content", new { kind, targetId, reason, note });

    private static async Task<List<AdminReport>> ReportsAsync(Actor admin) =>
        (await admin.Http.GetFromJsonAsync<List<AdminReport>>("/api/admin/reports?status=open"))!;

    // ── people ──

    [Fact]
    public async Task Anyone_can_be_reported_and_blocked_not_only_friends()
    {
        var (me, stranger) = (await app.PersonAsync(), await app.PersonAsync());

        var report = await me.Http.PostAsJsonAsync($"/api/users/{stranger.Id}/report", new { reason = "harassment" });
        var block = await me.Http.PutAsync($"/api/users/{stranger.Id}/block", null);

        Assert.Equal(HttpStatusCode.NoContent, report.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
        Assert.True(await app.WithDb(db => db.Set<UserBlock>().AnyAsync(b => b.BlockerId == me.Id && b.BlockedId == stranger.Id)));
    }

    [Fact]
    public async Task Every_report_is_pushed_to_the_admins()
    {
        var admin = await app.AdminAsync();
        var (me, other) = (await app.PersonAsync(), await app.PersonAsync());

        (await me.Http.PostAsJsonAsync($"/api/users/{other.Id}/report", new { reason = "spam" })).EnsureSuccessStatusCode();

        Assert.NotEmpty(app.Notifier.SentTo(admin.Id, ReportAlerts.PushType));
    }

    // ── content ──

    [Fact]
    public async Task A_party_can_be_reported_and_the_admin_sees_it_with_its_host()
    {
        var host = await app.HostAsync();
        var party = await app.PublishedPartyAsync(host);
        var (me, admin) = (await app.PersonAsync(), await app.AdminAsync());

        var response = await ReportContentAsync(me, "party", party, "offensive", "  Hateful poster.  ");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var report = (await ReportsAsync(admin)).Single(r => r.TargetId == party);
        Assert.Equal(("party", "offensive", "Hateful poster.", "Neon Friday"), (report.Kind, report.Reason, report.Note, report.TargetTitle));
        Assert.Equal((me.Id, host.Id), (report.Reporter.UserId, report.Reported.UserId));
        Assert.NotEmpty(app.Notifier.SentTo(admin.Id, ReportAlerts.PushType));
    }

    [Fact]
    public async Task A_venue_and_a_sign_can_be_reported_too()
    {
        var (host, venue) = await app.HostInAsync();
        var admin = await app.AdminAsync();
        var spot = await admin.SpotAsync();
        var sign = await host.BookedSignAsync(SignKit.Sign(spotId: spot.Id));
        var me = await app.PersonAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await ReportContentAsync(me, "venue", venue, "misleading")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ReportContentAsync(me, "sign", sign.Id, "spam")).StatusCode);

        var reports = await ReportsAsync(admin);
        Assert.Equal(host.Id, reports.Single(r => r.TargetId == venue).Reported.UserId);
        Assert.Equal(("sign", host.Id), reports.Single(r => r.TargetId == sign.Id) is var s ? (s.Kind, s.Reported.UserId) : default);
    }

    [Fact]
    public async Task A_content_report_needs_a_known_kind_a_known_reason_a_short_note_and_something_that_exists()
    {
        var party = await app.PublishedPartyAsync(await app.HostAsync());
        var me = await app.PersonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await ReportContentAsync(me, "person", party)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReportContentAsync(me, "party", party, "harassment")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ReportContentAsync(me, "party", party, "other", new string('x', 501))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ReportContentAsync(me, "party", Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PostAsJsonAsync("/api/reports/content", new { kind = "party", targetId = party, reason = "spam" })).StatusCode);
    }

    [Fact]
    public async Task The_admin_can_take_a_reported_party_down_and_its_guests_hear_it_was_cancelled()
    {
        var host = await app.HostAsync();
        var party = await app.PublishedPartyAsync(host);
        var guest = await app.UserAsync();
        await guest.BookedAsync(party, tickets: 2);
        var (me, admin) = (await app.PersonAsync(), await app.AdminAsync());
        (await ReportContentAsync(me, "party", party)).EnsureSuccessStatusCode();
        var report = (await ReportsAsync(admin)).Single(r => r.TargetId == party);

        var resolved = await admin.Http.PostAsJsonAsync($"/api/admin/reports/{report.Id}/resolve", new { action = "removeContent" });

        Assert.Equal(HttpStatusCode.NoContent, resolved.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.CreateClient().GetAsync($"/api/parties/{party}")).StatusCode);
        Assert.NotEmpty(app.Notifier.SentTo(guest.Id, "party_cancelled"));
    }

    [Fact]
    public async Task Removing_content_is_only_for_reports_about_content()
    {
        var (me, other, admin) = (await app.PersonAsync(), await app.PersonAsync(), await app.AdminAsync());
        (await me.Http.PostAsJsonAsync($"/api/users/{other.Id}/report", new { reason = "spam" })).EnsureSuccessStatusCode();
        var report = (await ReportsAsync(admin)).Single(r => r.Reported.UserId == other.Id);

        var response = await admin.Http.PostAsJsonAsync($"/api/admin/reports/{report.Id}/resolve", new { action = "removeContent" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ── names ──

    [Theory]
    [InlineData("Mila Perić", true)]
    [InlineData("Dino Hadžić", true)]
    [InlineData("Nikola Šćepanović", true)]
    [InlineData("Yoshitaka", true)]
    [InlineData("Therapist Tom", true)]
    [InlineData("Lars Pedersen", true)]
    [InlineData("Dick", false)]
    [InlineData("f u c k", false)]
    [InlineData("F*cker", true)] // not caught; reports are the net for the rest
    [InlineData("Пичка", false)]
    [InlineData("jebem ti", false)]
    [InlineData("KURVA", false)]
    [InlineData("n1gg3r", false)]
    [InlineData("peder", false)]
    public void The_name_filter_catches_slurs_and_profanity_but_not_ordinary_names(string name, bool allowed)
    {
        Assert.Equal(allowed, NameFilter.IsAllowed(name));
    }

    [Fact]
    public async Task A_shown_name_with_profanity_is_refused()
    {
        var me = await app.PersonAsync();

        var response = await me.Http.PatchAsJsonAsync("/api/me", new { displayName = "Kurac Palac" });

        Assert.Equal((HttpStatusCode.BadRequest, "name_not_allowed"), (response.StatusCode, (await response.ProblemAsync()).Code));
    }

    // ── legal pages ──

    [Theory]
    [InlineData("/privacy", "Privacy Policy")]
    [InlineData("/terms", "Terms of Use")]
    [InlineData("/support", "FindMyParty Support")]
    public async Task The_legal_pages_open_for_anyone_with_the_security_headers(string path, string heading)
    {
        var response = await app.CreateClient().GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"<h1>{heading}</h1>", html);
        Assert.Contains("support@findmyparty.app", html);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
        Assert.True(response.Headers.Contains("Referrer-Policy"));
    }

    [Fact]
    public async Task The_terms_promise_zero_tolerance_and_a_review_within_24_hours()
    {
        var html = await app.CreateClient().GetStringAsync("/terms");

        Assert.Contains("zero tolerance", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("24 hours", html);
        Assert.Contains("18", html);
    }

    [Fact]
    public async Task Every_inline_style_and_script_of_the_pages_is_allowed_by_the_policy_hash()
    {
        static string Hash(string text) =>
            "'sha256-" + Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))) + "'";
        var host = await app.HostAsync();
        var party = await app.PublishedPartyAsync(host);
        foreach (var path in new[] { "/privacy", $"/p/{party}" })
        {
            var response = await app.CreateClient().GetAsync(path);
            var html = await response.Content.ReadAsStringAsync();
            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            foreach (var tag in new[] { "style", "script" })
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, $"<{tag}>(.*?)</{tag}>", System.Text.RegularExpressions.RegexOptions.Singleline))
                    Assert.Contains(Hash(m.Groups[1].Value), csp);
        }
    }
}
