using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace FindMyParty.Api.Identity;

/// <summary>
/// Sign in with Apple's server side, which Apple requires for account deletion: the app's authorization code is
/// exchanged for a refresh token at sign-in, and that token is revoked when the account is deleted. Both are best
/// effort and never stop a sign-in or a deletion. Needs Apple:TeamId, Apple:KeyId and Apple:PrivateKey (the .p8 file's
/// contents); Apple:ClientId defaults to the bundle id. Without them both steps are skipped.
/// </summary>
public interface IAppleTokens
{
    /// <summary>The refresh token for this authorization code, or null when Apple is not set up or said no.</summary>
    Task<string?> ExchangeAsync(string authorizationCode, CancellationToken ct);

    /// <summary>Revokes the refresh token. Returns false when skipped or refused (logged).</summary>
    Task<bool> RevokeAsync(string refreshToken, CancellationToken ct);
}

public sealed class AppleTokens(IConfiguration config, IHttpClientFactory http, TimeProvider time, ILogger<AppleTokens> logger) : IAppleTokens, IDisposable
{
    public const string HttpClientName = "apple-id";
    public const string TokenUrl = "https://appleid.apple.com/auth/token";
    public const string RevokeUrl = "https://appleid.apple.com/auth/revoke";
    public const string DefaultClientId = "com.fmpglobalinc.findmyparty";

    private readonly Lock _gate = new();
    private ECDsa? _key;
    private (string Secret, DateTimeOffset Until)? _secret;

    private string ClientId => config["Apple:ClientId"] is { Length: > 0 } id ? id
        : config["Apple:BundleId"] is { Length: > 0 } bundle ? bundle : DefaultClientId;

    private bool IsConfigured =>
        !string.IsNullOrWhiteSpace(config["Apple:TeamId"]) && !string.IsNullOrWhiteSpace(config["Apple:KeyId"])
        && !string.IsNullOrWhiteSpace(config["Apple:PrivateKey"]);

    public async Task<string?> ExchangeAsync(string authorizationCode, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            logger.LogInformation("Apple authorization code not exchanged: Apple:TeamId, Apple:KeyId and Apple:PrivateKey are not all set");
            return null;
        }

        using var response = await PostAsync(TokenUrl, new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret(),
            ["code"] = authorizationCode,
            ["grant_type"] = "authorization_code",
        }, ct);
        if (response is null) return null;
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Apple refused the authorization code: {Status} {Error}", (int)response.StatusCode, await ErrorAsync(response, ct));
            return null;
        }

        var body = await response.Content.ReadFromJsonAsync<TokenResponse>(ct);
        if (string.IsNullOrEmpty(body?.refresh_token))
        {
            logger.LogWarning("Apple answered the authorization code without a refresh token");
            return null;
        }
        return body.refresh_token;
    }

    public async Task<bool> RevokeAsync(string refreshToken, CancellationToken ct)
    {
        if (!IsConfigured)
        {
            logger.LogInformation("Apple token not revoked: Apple:TeamId, Apple:KeyId and Apple:PrivateKey are not all set");
            return false;
        }

        using var response = await PostAsync(RevokeUrl, new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret(),
            ["token"] = refreshToken,
            ["token_type_hint"] = "refresh_token",
        }, ct);
        if (response is null) return false;
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Apple refused to revoke a token: {Status} {Error}", (int)response.StatusCode, await ErrorAsync(response, ct));
            return false;
        }
        return true;
    }

    private async Task<HttpResponseMessage?> PostAsync(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        try
        {
            return await http.CreateClient(HttpClientName).PostAsync(url, new FormUrlEncodedContent(form), ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "Could not reach Apple at {Url}", url);
            return null;
        }
    }

    /// <summary>Apple's error code ("invalid_grant", …); never the body's tokens.</summary>
    private static async Task<string?> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return (await response.Content.ReadFromJsonAsync<ErrorResponse>(ct))?.error;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The client secret: a JWT signed with the team's key (ES256), as Apple describes for /auth/token and /auth/revoke.
    /// Made once and reused for a day.
    /// </summary>
    private string ClientSecret()
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_secret is { } cached && cached.Until > now) return cached.Secret;

            _key ??= ReadKey(config["Apple:PrivateKey"]!);
            var signingKey = new ECDsaSecurityKey(_key)
            {
                KeyId = config["Apple:KeyId"],
                CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
            };
            var token = new JwtSecurityTokenHandler().CreateJwtSecurityToken(
                issuer: config["Apple:TeamId"],
                audience: "https://appleid.apple.com",
                subject: new ClaimsIdentity([new Claim("sub", ClientId)]),
                notBefore: now.UtcDateTime,
                expires: now.UtcDateTime.AddDays(2),
                issuedAt: now.UtcDateTime,
                signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.EcdsaSha256));
            var secret = new JwtSecurityTokenHandler().WriteToken(token);
            _secret = (secret, now.AddDays(1));
            return secret;
        }
    }

    /// <summary>The .p8 contents, as pasted into a setting: with or without the PEM lines, newlines real or written as \n.</summary>
    public static ECDsa ReadKey(string text)
    {
        var pem = text.Replace("\\n", "\n").Trim();
        if (!pem.Contains("-----BEGIN", StringComparison.Ordinal))
            pem = $"-----BEGIN PRIVATE KEY-----\n{pem}\n-----END PRIVATE KEY-----";
        var key = ECDsa.Create();
        key.ImportFromPem(pem);
        return key;
    }

    public void Dispose() => _key?.Dispose();

    // ReSharper disable InconsistentNaming: Apple's field names.
    private record TokenResponse(string? refresh_token);
    private record ErrorResponse(string? error);
}

/// <summary>
/// Keeps a provider's refresh token unreadable in the database: AES-GCM with a key derived from Jwt:Key (HKDF), so a
/// copy of the database alone does not give the tokens away. Should Jwt:Key change, older tokens simply cannot be read
/// any more (revoking them is skipped and logged).
/// </summary>
public class ProviderTokenCipher(IConfiguration config)
{
    private const string Version = "v1:";

    private byte[] Key() => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(config["Jwt:Key"] ?? ""), 32,
        info: "findmyparty:provider-refresh-token"u8.ToArray());

    public string Protect(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(AesGcm.NonceByteSizes.MaxSize);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using (var aes = new AesGcm(Key(), tag.Length)) aes.Encrypt(nonce, data, cipher, tag);
        return Version + Convert.ToBase64String([.. nonce, .. tag, .. cipher]);
    }

    /// <summary>The token, or null when it cannot be read (another key, or not ours).</summary>
    public string? Unprotect(string? stored)
    {
        if (stored is null || !stored.StartsWith(Version, StringComparison.Ordinal)) return null;
        try
        {
            var all = Convert.FromBase64String(stored[Version.Length..]);
            var nonceSize = AesGcm.NonceByteSizes.MaxSize;
            var tagSize = AesGcm.TagByteSizes.MaxSize;
            if (all.Length < nonceSize + tagSize) return null;
            var plain = new byte[all.Length - nonceSize - tagSize];
            using var aes = new AesGcm(Key(), tagSize);
            aes.Decrypt(all.AsSpan(0, nonceSize), all.AsSpan(nonceSize + tagSize), all.AsSpan(nonceSize, tagSize), plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
