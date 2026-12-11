using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Google.Apis.Auth;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FindMyParty.Api.Identity;

public record ExternalIdentity(string Email, string ProviderId, string? Name, bool EmailVerified);

/// <summary>The provider's token is not valid: bad signature, wrong audience, expired, a nonce that does not match. A 401.</summary>
public class ExternalTokenException(string message, Exception? inner = null) : Exception(message, inner);

public interface IExternalAuthService
{
    /// <summary>
    /// Validates a Google or Apple id token. Throws ExternalTokenException if the token is not valid; anything else
    /// it throws (the provider's keys could not be fetched, …) is a fault on our side or theirs, not the user's.
    /// `nonce` is checked for Apple when given: the token must carry its SHA-256 (hex), as Apple's docs describe.
    /// </summary>
    Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? nonce = null);
}

public class ExternalAuthService(IConfiguration config, ILogger<ExternalAuthService> logger) : IExternalAuthService
{
    // Caches Apple's signing keys and refreshes them when Apple rotates.
    private static readonly ConfigurationManager<OpenIdConnectConfiguration> AppleConfig =
        new("https://appleid.apple.com/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever());

    public Task<ExternalIdentity> ValidateAsync(string provider, string idToken, string? nonce = null) =>
        provider.ToLowerInvariant() switch
        {
            "google" => ValidateGoogleAsync(idToken),
            "apple" => ValidateAppleAsync(idToken, nonce),
            _ => throw new ExternalTokenException($"Unsupported provider: {provider}")
        };

    private async Task<ExternalIdentity> ValidateGoogleAsync(string idToken)
    {
        var settings = new GoogleJsonWebSignature.ValidationSettings { Audience = [config["Google:ClientId"]!] };
        GoogleJsonWebSignature.Payload payload;
        try
        {
            payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
        }
        catch (InvalidJwtException e)
        {
            throw new ExternalTokenException("Google token is not valid.", e);
        }
        return new ExternalIdentity(payload.Email, payload.Subject, payload.Name, payload.EmailVerified);
    }

    private async Task<ExternalIdentity> ValidateAppleAsync(string identityToken, string? nonce)
    {
        ClaimsPrincipal principal;
        try
        {
            principal = await ValidateAppleTokenAsync(identityToken);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            // Apple rotated its keys since we fetched them: fetch again once.
            logger.LogInformation("Apple token signed with a key we do not have yet; fetching Apple's keys again");
            AppleConfig.RequestRefresh();
            try
            {
                principal = await ValidateAppleTokenAsync(identityToken);
            }
            catch (Exception e) when (e is SecurityTokenException or ArgumentException)
            {
                throw new ExternalTokenException("Apple token is not valid.", e);
            }
        }
        catch (Exception e) when (e is SecurityTokenException or ArgumentException)
        {
            throw new ExternalTokenException("Apple token is not valid.", e);
        }

        var sub = principal.FindFirst("sub")?.Value
                  ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value
                  ?? throw new ExternalTokenException("Apple token missing sub claim");
        var email = principal.FindFirst("email")?.Value ?? principal.FindFirst(ClaimTypes.Email)?.Value;

        if (!string.IsNullOrEmpty(nonce) && !NonceMatches(principal.FindFirst("nonce")?.Value, nonce))
            throw new ExternalTokenException("Apple token nonce does not match.");

        // Apple sends the real email only on the first sign-in; afterwards the account is found by `sub` and the stand-in
        // address (made from `sub`, matching nobody else) counts as verified. A real address is verified only when Apple
        // says so (`email_verified` comes as true or "true"; Sign in with Apple at Work & School can send false).
        if (string.IsNullOrEmpty(email))
            return new ExternalIdentity($"{sub}@privaterelay.appleid.com", sub, null, EmailVerified: true);
        var verified = string.Equals(principal.FindFirst("email_verified")?.Value, "true", StringComparison.OrdinalIgnoreCase);
        return new ExternalIdentity(email, sub, null, EmailVerified: verified);
    }

    private async Task<ClaimsPrincipal> ValidateAppleTokenAsync(string identityToken)
    {
        var oidc = await AppleConfig.GetConfigurationAsync(CancellationToken.None);
        return new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(identityToken, new TokenValidationParameters
        {
            ValidIssuer = "https://appleid.apple.com",
            ValidAudience = config["Apple:BundleId"],
            IssuerSigningKeys = oidc.SigningKeys,
            ValidateLifetime = true,
        }, out _);
    }

    /// <summary>The app sends the raw nonce to us and its SHA-256 (hex) to Apple, which puts that in the token.</summary>
    public static bool NonceMatches(string? tokenNonce, string rawNonce)
    {
        if (string.IsNullOrEmpty(tokenNonce)) return false;
        var expected = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawNonce)));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(tokenNonce.ToLowerInvariant()));
    }
}
