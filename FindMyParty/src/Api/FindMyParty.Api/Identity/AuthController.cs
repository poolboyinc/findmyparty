using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Parties;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace FindMyParty.Api.Identity;

[ApiController]
[Route("api/auth")]
public class AuthController(
    UserManager<ApplicationUser> userManager,
    TokenService tokens,
    IExternalAuthService externalAuth,
    IAppleTokens apple,
    ProviderTokenCipher cipher,
    LoginThrottle loginThrottle,
    AppDbContext db,
    IEnumerable<IAccountCleanup> cleanups,
    ILogger<AuthController> logger) : ControllerBase
{
    public const string AppleProvider = "apple";
    public const string RefreshTokenName = "refresh_token";

    /// <summary>
    /// A refused sign-up in Identity's shape (a list of `{ code, description }`). An address that already has an account
    /// gets this too, worded so it does not say whether one exists.
    /// </summary>
    private static IdentityError RegistrationFailed() => new()
    {
        Code = "registration_failed",
        Description = "We could not create an account with these details. If you already have an account, log in or reset your password."
    };

    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        if (!NameFilter.IsAllowed(request.UserName))
            return BadRequest(new[] { new IdentityError { Code = "name_not_allowed", Description = "That user name is not allowed. Pick another one." } });
        if (await Bans.IsBannedIdentityAsync(db, request.Email, [], ct))
            return BadRequest(new[] { RegistrationFailed() });

        var user = new ApplicationUser { UserName = request.UserName, Email = request.Email };
        var result = await userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
            return BadRequest(result.Errors.Select(e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail) ? RegistrationFailed() : e).ToList());

        await userManager.AddToRoleAsync(user, Roles.User);
        return Ok(await tokens.IssueAsync(user));
    }

    /// <summary>
    /// 401 for an unknown account, a wrong password and a locked account alike, so the answer tells nobody which accounts
    /// exist or are locked. Only the right password on a banned account hears that it was closed.
    /// </summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        if (!loginThrottle.TryAcquire(HttpContext, request.Email)) return StatusCode(StatusCodes.Status429TooManyRequests);

        // `Email` doubles as a username: looked up by email if it contains '@'.
        var user = request.Email.Contains('@')
            ? await userManager.FindByEmailAsync(request.Email)
            : await userManager.FindByNameAsync(request.Email);
        if (user == null) return Unauthorized();

        if (await userManager.IsLockedOutAsync(user))
        {
            if (Bans.IsBanned(user, DateTimeOffset.UtcNow) && await userManager.CheckPasswordAsync(user, request.Password))
                throw Bans.Closed();
            return Unauthorized();
        }
        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user); // counts towards the lockout
            return Unauthorized();
        }
        await userManager.ResetAccessFailedCountAsync(user);

        return Ok(await tokens.IssueAsync(user));
    }

    /// <summary>Not on the per-address sign-in limit: a whole venue on one Wi-Fi refreshes all night.</summary>
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request)
    {
        var pair = await tokens.RefreshAsync(request.UserId, request.RefreshToken);
        return pair is null ? Unauthorized() : Ok(pair);
    }

    /// <summary>Signs this device out. Other devices stay signed in.</summary>
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(LogoutRequest request)
    {
        await tokens.RevokeAsync(request.RefreshToken);
        return NoContent();
    }

    /// <summary>
    /// Sign in with Google or Apple. 401 for a token that is not valid (or an unverified email), 503 when the provider
    /// could not be checked, 403 account_closed for a banned account or a banned person's identity.
    /// </summary>
    [HttpPost("external")]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ExternalSignIn(ExternalAuthRequest request, CancellationToken ct)
    {
        var provider = (request.Provider ?? "").Trim().ToLowerInvariant();
        ExternalIdentity identity;
        try
        {
            identity = await externalAuth.ValidateAsync(provider, request.IdToken, request.Nonce);
        }
        catch (ExternalTokenException e)
        {
            logger.LogInformation("Refused a {Provider} token: {Reason}", provider, e.Message);
            return Unauthorized(new { message = "Invalid provider token." });
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogError(e, "Could not check a {Provider} token", provider);
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Signing in with this provider is not available right now. Try again in a moment.",
                "provider_unavailable");
        }
        if (!identity.EmailVerified)
            return Unauthorized(new { message = "This email is not verified with the provider." });

        var user = await userManager.FindByLoginAsync(provider, identity.ProviderId);
        if (user is not null)
        {
            if (Bans.IsBanned(user, DateTimeOffset.UtcNow)) throw Bans.Closed();
        }
        else
        {
            if (await Bans.IsBannedIdentityAsync(db, identity.Email, [(provider, identity.ProviderId)], ct)) throw Bans.Closed();

            user = await userManager.FindByEmailAsync(identity.Email);
            if (user is not null)
            {
                if (Bans.IsBanned(user, DateTimeOffset.UtcNow)) throw Bans.Closed();
                if (!user.EmailConfirmed)
                {
                    // A password account that never proved it owns this address. Whoever just proved it with Google or Apple
                    // does: they get the account, and whatever password someone else may have set on it stops working.
                    if ((await userManager.GetLoginsAsync(user)).Count > 0)
                        throw ApiException.Conflict("An account with this email already exists. Log in with your password.", "account_exists");
                    await TakeOverAsync(user, provider);
                }
            }
            else
            {
                var userName = await GenerateUniqueUserNameAsync(request.Name ?? identity.Name ?? identity.Email);
                user = new ApplicationUser { UserName = userName, Email = identity.Email, EmailConfirmed = true };
                var created = await userManager.CreateAsync(user);
                if (!created.Succeeded) return BadRequest(created.Errors);
                await userManager.AddToRoleAsync(user, Roles.User);
            }
            await userManager.AddLoginAsync(user, new UserLoginInfo(provider, identity.ProviderId, provider));
        }

        if (provider == AppleProvider && !string.IsNullOrWhiteSpace(request.AuthorizationCode))
            await KeepAppleTokenAsync(user, request.AuthorizationCode.Trim(), ct);

        return Ok(await tokens.IssueAsync(user));
    }

    /// <summary>The proven owner of the address takes the unconfirmed password account: no password, every device out.</summary>
    private async Task TakeOverAsync(ApplicationUser user, string provider)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (await userManager.HasPasswordAsync(user)) Check(await userManager.RemovePasswordAsync(user));
        user.EmailConfirmed = true;
        Check(await userManager.UpdateAsync(user));
        Check(await userManager.SetLockoutEndDateAsync(user, null));
        Check(await userManager.ResetAccessFailedCountAsync(user));
        await tokens.RevokeAllAsync(user.Id);
        await tx.CommitAsync();
        logger.LogWarning("{Provider} sign-in proved the email of unconfirmed password account {UserId}: linked it, removed its password and signed it out everywhere",
            provider, user.Id);

        static void Check(IdentityResult result)
        {
            if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        }
    }

    /// <summary>Exchanges Apple's code for a refresh token and keeps it encrypted, to revoke it when the account goes. Never fails the sign-in.</summary>
    private async Task KeepAppleTokenAsync(ApplicationUser user, string authorizationCode, CancellationToken ct)
    {
        try
        {
            if (await apple.ExchangeAsync(authorizationCode, ct) is not { } refreshToken) return;
            await userManager.SetAuthenticationTokenAsync(user, AppleProvider, RefreshTokenName, cipher.Protect(refreshToken));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "Could not keep the Apple refresh token for {UserId}", user.Id);
        }
    }

    /// <summary>
    /// Permanently deletes the signed-in user's account and what hangs off it: their bookings (spots not yet used go back),
    /// and for a host their venue and parties (cancelled, with the bookings on them). Each feature removes or anonymises
    /// its own rows through an IAccountCleanup, in the same transaction: either everything goes or nothing does.
    /// Afterwards, the account's Sign in with Apple access is revoked (best effort).
    /// </summary>
    [HttpDelete("account")]
    [Authorize]
    public async Task<IActionResult> DeleteAccount()
    {
        var user = await userManager.GetUserAsync(User);
        if (user == null) return Unauthorized();
        var userId = Guid.Parse(user.Id);
        var now = DateTime.UtcNow;

        var appleStored = await userManager.GetAuthenticationTokenAsync(user, AppleProvider, RefreshTokenName);
        var hasApple = (await userManager.GetLoginsAsync(user)).Any(l => l.LoginProvider == AppleProvider);

        await using var tx = await db.Database.BeginTransactionAsync();

        // A banned person leaving does not get a clean slate: their address and sign-in subjects are remembered (hashed).
        if (Bans.IsBanned(user, DateTimeOffset.UtcNow)) await Bans.RememberAsync(db, user.Id, now, HttpContext.RequestAborted);

        // As a guest: give back the spots nobody has used yet, then remove the bookings. Guests already inside stay counted.
        var held = await db.Bookings
            .Where(b => b.UserId == userId && b.Status != BookingStatus.Cancelled && b.Status != BookingStatus.Expired)
            .GroupBy(b => b.PartyId)
            .Select(g => new { PartyId = g.Key, Tickets = g.Sum(b => b.TicketCount - b.CheckedInCount) })
            .ToListAsync();
        foreach (var h in held.Where(h => h.Tickets > 0))
            await BookingService.ReleaseAsync(db, h.PartyId, h.Tickets, HttpContext.RequestAborted);
        await db.Bookings.Where(b => b.UserId == userId).ExecuteDeleteAsync();

        // As a host: cancel their parties and the bookings on them. Rows stay so guests still see "cancelled".
        var partyIds = await db.Parties.Where(p => p.HostId == userId && !p.IsDeleted).Select(p => p.Id).ToListAsync();
        if (partyIds.Count > 0)
        {
            await db.Bookings.Where(b => partyIds.Contains(b.PartyId) && b.Status != BookingStatus.Cancelled)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, BookingStatus.Cancelled));
            await db.Parties.Where(p => partyIds.Contains(p.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PartyStatus.Cancelled).SetProperty(p => p.TicketsSold, 0));
        }

        // What other features keep about this account. One that fails stops the whole deletion.
        foreach (var cleanup in cleanups)
            await cleanup.DeleteAsync(userId, HttpContext.RequestAborted);

        // The user row takes roles, external logins, stored provider tokens, refresh tokens and the venue profile with it.
        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            logger.LogWarning("Account deletion failed for {UserId}: {Errors}", user.Id, string.Join("; ", result.Errors.Select(e => e.Description)));
            return Problem(statusCode: StatusCodes.Status500InternalServerError, title: "Could not delete account");
        }
        await tx.CommitAsync();
        logger.LogInformation("Account deleted for {UserId}", user.Id);

        await RevokeAppleAsync(user.Id, appleStored, hasApple);
        return NoContent();
    }

    /// <summary>Apple asks apps to revoke Sign in with Apple when an account is deleted. Best effort: logged, never fails the deletion.</summary>
    private async Task RevokeAppleAsync(string userId, string? stored, bool hasApple)
    {
        if (stored is null)
        {
            if (hasApple) logger.LogInformation("No Apple refresh token kept for deleted account {UserId}; nothing to revoke", userId);
            return;
        }
        if (cipher.Unprotect(stored) is not { } refreshToken)
        {
            logger.LogWarning("The Apple refresh token of deleted account {UserId} could not be read; not revoked", userId);
            return;
        }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            if (await apple.RevokeAsync(refreshToken, timeout.Token))
                logger.LogInformation("Revoked Sign in with Apple for deleted account {UserId}", userId);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Revoking Sign in with Apple failed for deleted account {UserId}", userId);
        }
    }

    /// <summary>
    /// "Mila Perić" → "MilaPeric": user names keep to letters and digits Identity accepts. Accents come off
    /// (ć → c, š → s, ž → z); the letters that are not a base letter with an accent are spelled out.
    /// </summary>
    public static string Ascii(string text)
    {
        var spelled = text.Replace("đ", "dj").Replace("Đ", "Dj").Replace("ß", "ss").Replace("ø", "o").Replace("Ø", "O")
            .Replace("ł", "l").Replace("Ł", "L").Replace("æ", "ae").Replace("Æ", "Ae");
        var decomposed = spelled.Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
            != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }

    private async Task<string> GenerateUniqueUserNameAsync(string displayName)
    {
        var baseName = new string(Ascii(displayName.Split('@')[0]).Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').Take(20).ToArray());
        if (string.IsNullOrEmpty(baseName) || !NameFilter.IsAllowed(baseName)) baseName = "user";

        var candidate = baseName;
        var counter = 1;
        while (await userManager.FindByNameAsync(candidate) != null)
            candidate = $"{baseName}{counter++}";
        return candidate;
    }
}
