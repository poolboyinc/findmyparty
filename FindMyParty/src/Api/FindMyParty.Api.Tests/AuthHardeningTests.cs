using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using FindMyParty.Api.Common;
using FindMyParty.Api.Friends;
using FindMyParty.Api.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.Internal;
using Xunit;

namespace FindMyParty.Api.Tests;

/// <summary>Records what the API asked of Apple instead of calling it.</summary>
public class FakeAppleTokens : IAppleTokens
{
    public ConcurrentQueue<string> Exchanged { get; } = new();
    public ConcurrentQueue<string> Revoked { get; } = new();

    public Task<string?> ExchangeAsync(string authorizationCode, CancellationToken ct)
    {
        Exchanged.Enqueue(authorizationCode);
        return Task.FromResult<string?>("apple-refresh-for-" + authorizationCode);
    }

    public Task<bool> RevokeAsync(string refreshToken, CancellationToken ct)
    {
        Revoked.Enqueue(refreshToken);
        return Task.FromResult(true);
    }
}

/// <summary>A provider that cannot be reached: its keys do not load.</summary>
public class BrokenExternalAuth : IExternalAuthService
{
    public Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? nonce = null) =>
        throw new HttpRequestException("appleid.apple.com did not answer");
}

/// <summary>Sessions, bans, sign-in limits, Google and Apple: the pre-launch hardening.</summary>
[Collection("api")]
public class AuthHardeningTests(TestApp app)
{
    private static Task<HttpResponseMessage> Refresh(HttpClient http, string refreshToken) =>
        http.PostAsJsonAsync("/api/auth/refresh", new { refreshToken });

    private Task Ban(Guid userId) => app.EditUserAsync(userId, u => { u.LockoutEnabled = true; u.LockoutEnd = ReportService.Banned; });

    private static async Task<string?> CodeOf(HttpResponseMessage response) => (await response.ProblemAsync()).Code;

    // ── refresh tokens ──

    [Fact]
    public async Task A_used_refresh_token_coming_back_signs_its_whole_sign_in_out_but_not_other_devices()
    {
        var phone = await app.UserAsync();
        var tablet = await app.LoginAsync(phone.Email);
        var http = app.CreateClient();
        var next = (await (await Refresh(http, phone.Tokens.RefreshToken)).Content.ReadFromJsonAsync<LoginResponse>())!;
        var later = (await (await Refresh(http, next.RefreshToken)).Content.ReadFromJsonAsync<LoginResponse>())!; // the chain moved on

        var replayed = await Refresh(http, phone.Tokens.RefreshToken); // a thief uses the old one

        Assert.Equal(HttpStatusCode.Unauthorized, replayed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(http, later.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Refresh(http, tablet.Tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task A_banned_account_cannot_refresh()
    {
        var user = await app.UserAsync();
        await Ban(user.Id);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Refresh(app.CreateClient(), user.Tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refreshing_and_signing_out_are_not_on_the_per_address_sign_in_limit()
    {
        using var limited = app.With(new() { ["RateLimits:AuthPerMinute"] = "1" });
        var http = limited.CreateClient();
        var user = await app.UserAsync();

        var token = user.Tokens.RefreshToken;
        for (var i = 0; i < 3; i++)
        {
            var response = await Refresh(http, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            token = (await response.Content.ReadFromJsonAsync<LoginResponse>())!.RefreshToken;
        }
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync("/api/auth/logout", new { refreshToken = token })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsJsonAsync("/api/auth/logout", new { refreshToken = token })).StatusCode);
    }

    [Fact]
    public async Task The_login_limit_counts_each_account_from_an_address_on_its_own()
    {
        using var limited = app.With(new() { ["RateLimits:AuthPerMinute"] = "2" });
        var http = limited.CreateClient();
        Task<HttpResponseMessage> Login(string email) => http.PostAsJsonAsync("/api/auth/login", new { email, password = "wrong-password1" });

        var mila = new[] { await Login("mila@example.test"), await Login("MILA@example.test "), await Login("mila@example.test") };
        var luka = await Login("luka@example.test");

        Assert.Equal(HttpStatusCode.TooManyRequests, mila[2].StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, luka.StatusCode);
    }

    // ── bans ──

    [Fact]
    public async Task A_banned_account_hears_it_was_closed_only_with_its_right_password()
    {
        var user = await app.UserAsync();
        await Ban(user.Id);
        var http = app.CreateClient();

        var right = await http.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = Actor.DefaultPassword });
        var wrong = await http.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = "wrong-password1" });

        Assert.Equal((HttpStatusCode.Forbidden, "account_closed"), (right.StatusCode, await CodeOf(right)));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Fact]
    public async Task A_banned_account_cannot_sign_in_with_google()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var token = "g-banned-" + Guid.NewGuid();
        app.ExternalAuth.Tokens[token] = new ExternalIdentity(email, "g-" + Guid.NewGuid(), "Banned", EmailVerified: true);
        var http = app.CreateClient();
        var first = await http.PostAsJsonAsync("/api/auth/external", new { provider = "google", idToken = token });
        var id = await app.WithDb(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        await Ban(Guid.Parse(id));

        var again = await http.PostAsJsonAsync("/api/auth/external", new { provider = "google", idToken = token });

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal((HttpStatusCode.Forbidden, "account_closed"), (again.StatusCode, await CodeOf(again)));
    }

    [Fact]
    public async Task A_banned_person_who_deletes_their_account_cannot_come_back_with_the_same_email_or_google_account()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var subject = "g-" + Guid.NewGuid();
        var token = "g-comeback-" + Guid.NewGuid();
        app.ExternalAuth.Tokens[token] = new ExternalIdentity(email, subject, "Comeback", EmailVerified: true);
        var http = app.CreateClient();
        var tokens = (await (await http.PostAsJsonAsync("/api/auth/external", new { provider = "google", idToken = token })).Content.ReadFromJsonAsync<LoginResponse>())!;
        var id = Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken).Subject);
        var banned = new HttpClient(app.Server.CreateHandler()) { BaseAddress = http.BaseAddress };
        banned.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        await Ban(id);

        Assert.Equal(HttpStatusCode.NoContent, (await banned.DeleteAsync("/api/auth/account")).StatusCode);

        var withGoogle = await http.PostAsJsonAsync("/api/auth/external", new { provider = "google", idToken = token });
        var withPassword = await http.PostAsJsonAsync("/api/auth/register", new { userName = "u" + Guid.NewGuid().ToString("N")[..12], email = email.ToUpperInvariant(), password = Actor.DefaultPassword });
        Assert.Equal((HttpStatusCode.Forbidden, "account_closed"), (withGoogle.StatusCode, await CodeOf(withGoogle)));
        Assert.Equal(HttpStatusCode.BadRequest, withPassword.StatusCode);
        Assert.Contains("registration_failed", await withPassword.Content.ReadAsStringAsync());
        Assert.DoesNotContain(email, string.Join(" ", await app.WithDb(db => db.Set<BannedIdentity>().Select(b => b.Hash).ToListAsync())), StringComparison.OrdinalIgnoreCase);
    }

    // ── signing up ──

    [Fact]
    public async Task Signing_up_with_an_address_that_has_an_account_does_not_say_so()
    {
        var existing = await app.UserAsync();

        var response = await app.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { userName = "u" + Guid.NewGuid().ToString("N")[..12], email = existing.Email, password = Actor.DefaultPassword });

        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("registration_failed", body);
        Assert.DoesNotContain("DuplicateEmail", body);
        Assert.DoesNotContain("is already taken", body);
    }

    [Theory]
    [InlineData("fuck_this")]
    [InlineData("picka123")]
    [InlineData("j3b3m")]
    public async Task A_user_name_with_a_slur_or_profanity_is_refused(string userName)
    {
        var response = await app.CreateClient().PostAsJsonAsync("/api/auth/register",
            new { userName, email = $"{Guid.NewGuid():N}@example.test", password = Actor.DefaultPassword });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("name_not_allowed", await response.Content.ReadAsStringAsync());
    }

    // ── Google and Apple ──

    [Fact]
    public async Task A_provider_that_cannot_be_reached_is_a_503_not_a_wrong_token()
    {
        using var broken = app.WithServices(s => { s.RemoveAll<IExternalAuthService>(); s.AddSingleton<IExternalAuthService, BrokenExternalAuth>(); });

        var unreachable = await broken.CreateClient().PostAsJsonAsync("/api/auth/external", new { provider = "apple", idToken = "x" });
        var wrong = await app.CreateClient().PostAsJsonAsync("/api/auth/external", new { provider = "apple", idToken = "not-a-token-we-know" });

        Assert.Equal((HttpStatusCode.ServiceUnavailable, "provider_unavailable"), (unreachable.StatusCode, await CodeOf(unreachable)));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Fact]
    public async Task Apple_sign_in_keeps_the_refresh_token_encrypted_and_deleting_the_account_revokes_it()
    {
        var apple = new FakeAppleTokens();
        using var withApple = app.WithServices(s => { s.RemoveAll<IAppleTokens>(); s.AddSingleton<IAppleTokens>(apple); });
        var token = "a-" + Guid.NewGuid();
        var code = "code-" + Guid.NewGuid();
        app.ExternalAuth.Tokens[token] = new ExternalIdentity($"{Guid.NewGuid():N}@privaterelay.appleid.com", "a-" + Guid.NewGuid(), null, EmailVerified: true);

        var signIn = await withApple.CreateClient().PostAsJsonAsync("/api/auth/external",
            new { provider = "apple", idToken = token, authorizationCode = code, nonce = "raw-nonce" });
        var tokens = (await signIn.Content.ReadFromJsonAsync<LoginResponse>())!;
        var userId = new JwtSecurityTokenHandler().ReadJwtToken(tokens.AccessToken).Subject;
        var stored = await app.WithDb(db => db.UserTokens.Where(t => t.UserId == userId && t.LoginProvider == "apple").Select(t => t.Value).SingleAsync());

        var http = withApple.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", tokens.AccessToken);
        var deleted = await http.DeleteAsync("/api/auth/account");

        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Equal("raw-nonce", app.ExternalAuth.Nonces[token]);
        Assert.Contains(code, apple.Exchanged);
        Assert.DoesNotContain(code, stored);
        Assert.StartsWith("v1:", stored);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Contains("apple-refresh-for-" + code, apple.Revoked);
    }

    [Fact]
    public void Apple_nonces_are_compared_by_their_sha256()
    {
        const string raw = "c5a1f0f4-raw";
        var hashed = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(raw)));

        Assert.True(ExternalAuthService.NonceMatches(hashed, raw));
        Assert.True(ExternalAuthService.NonceMatches(hashed.ToUpperInvariant(), raw));
        Assert.False(ExternalAuthService.NonceMatches(hashed, hashed)); // the hash itself is not the nonce
        Assert.False(ExternalAuthService.NonceMatches(null, raw));
    }

    [Fact]
    public void Provider_tokens_are_only_readable_with_the_same_signing_key()
    {
        static ProviderTokenCipher With(string key) =>
            new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = key }).Build());
        var cipher = With("a-signing-key-long-enough-for-hmac-sha256-000000");

        var stored = cipher.Protect("r.apple.token");

        Assert.Equal("r.apple.token", cipher.Unprotect(stored));
        Assert.Null(With("another-signing-key-long-enough-for-hmac-sha256-1").Unprotect(stored));
        Assert.Null(cipher.Unprotect("garbage"));
    }

    // ── start-up ──

    [Fact]
    public void Production_needs_its_public_address()
    {
        static IConfiguration Settings(string? url) =>
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Links.BaseUrlSetting] = url }).Build();
        var production = new HostingEnvironment { EnvironmentName = "Production" };

        Assert.Throws<InvalidOperationException>(() => Links.RequireBaseUrl(Settings(null), production));
        Assert.Throws<InvalidOperationException>(() => Links.RequireBaseUrl(Settings("api.example.com"), production));
        Links.RequireBaseUrl(Settings("https://api.example.com"), production);
        Links.RequireBaseUrl(Settings(null), new HostingEnvironment { EnvironmentName = "Development" });
    }
}
