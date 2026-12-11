using System.Text;
using System.Threading.RateLimiting;
using FindMyParty.Api.Bookings;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Demo;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using FindMyParty.Api.Storage;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Production logs are one JSON object per line, so the host's log search can read the fields.
if (builder.Environment.IsProduction())
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(o => o.UseUtcTimestamp = true);
}

// Crash and error reports go to Sentry only when Sentry__Dsn is set; without it nothing is sent anywhere.
if (config["Sentry:Dsn"] is { Length: > 0 } sentryDsn)
{
    builder.WebHost.UseSentry(o =>
    {
        o.Dsn = sentryDsn;
        o.Environment = builder.Environment.EnvironmentName;
        o.SendDefaultPii = false; // no addresses, cookies or request bodies
        o.MaxRequestBodySize = Sentry.Extensibility.RequestSize.None;
        o.TracesSampleRate = config.GetValue("Sentry:TracesSampleRate", 0.0);
    });
}

// Links in mails and share pages must point at our own address, never at whatever Host a request claims.
Links.RequireBaseUrl(config, builder.Environment);

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(config.GetConnectionString("DefaultConnection")));

builder.Services
    .AddIdentityCore<ApplicationUser>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        o.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

var jwt = config.GetSection("Jwt");
SigningKey.Require(jwt["Key"], builder.Environment.IsDevelopment());
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt["Issuer"],
            ValidAudience = jwt["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<PassService>();
builder.Services.AddScoped<PartyReader>();
builder.Services.AddScoped<DemoSeeder>();
if (config.GetValue<bool>("Seed:Demo")) builder.Services.AddHostedService<DemoRefresher>();
builder.Services.AddSingleton<IExternalAuthService, ExternalAuthService>();
builder.Services.AddSingleton<IAppleTokens, AppleTokens>();
builder.Services.AddHttpClient(AppleTokens.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddSingleton<ProviderTokenCipher>();
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<IImageStorage, S3ImageStorage>();

// Shared plumbing for features, then the features themselves. This file does not grow with them:
// a feature registers its own services in a class that implements IFeature (see Common/Features.cs).
builder.Services.AddHttpClient();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddFeatures(config);

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
// Railway (and any proxy) puts the real client address in X-Forwarded-For. Without this every
// user shares one address, and one rate-limit bucket.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1; // trust only the entry added by the nearest proxy
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    static RateLimitPartition<string> PerMinute(HttpContext ctx, string key, string setting, int fallback) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue($"RateLimits:{setting}", fallback),
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });

    static string Address(HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // Signing up, Google/Apple sign-in and password-reset mails: per address, strict. Logging in has its own limit
    // per address and account (LoginThrottle); refreshing, signing out and deleting the account only the general one,
    // so a venue's Wi-Fi or a carrier's shared address does not sign a whole room out.
    o.AddPolicy("auth", ctx => PerMinute(ctx, "auth:" + Address(ctx), "AuthPerMinute", 10));

    // Everything: per signed-in user, or per address when anonymous.
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
        PerMinute(ctx, ctx.User.Identity?.IsAuthenticated == true ? "user:" + ctx.User.UserIdString() : "ip:" + Address(ctx), "GeneralPerMinute", 240));
});
builder.Services.AddControllers();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    // Tests build the schema straight from the model, so they need no migration. Everything else migrates.
    var appDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (app.Environment.IsEnvironment("Testing")) await appDb.Database.EnsureCreatedAsync();
    else await DatabaseStart.PrepareAsync(appDb, config, app.Logger, app.Environment);
    var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (var role in Roles.All)
        if (!await roles.RoleExistsAsync(role))
            await roles.CreateAsync(new IdentityRole(role));

    // Demo data, only when asked for: Seed__Demo=true (and optionally Seed__OwnerEmail). The owner's roles are granted
    // here, at start-up only. A fault in the demo data is logged and the API starts anyway: it must not crash-loop.
    if (config.GetValue<bool>("Seed:Demo"))
    {
        try
        {
            await scope.ServiceProvider.GetRequiredService<DemoSeeder>().EnsureAsync(config["Seed:OwnerEmail"], grantOwnerRoles: true);
        }
        catch (Exception e)
        {
            app.Logger.LogError(e, "Demo data could not be prepared at start-up; starting without it (the refresher tries again)");
        }
    }

    // Admins: register in the app, then set Bootstrap__AdminEmail to that address (several: separate them with
    // commas) and restart. Granted at start-up only; an address with no account yet is picked up at a later restart.
    // The email need not be confirmed: password accounts are not confirmed by mail.
    if (config["Bootstrap:AdminEmail"] is { Length: > 0 } adminEmails)
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        foreach (var adminEmail in adminEmails.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (await users.FindByEmailAsync(adminEmail) is { } owner && !await users.IsInRoleAsync(owner, Roles.Admin))
            {
                await users.AddToRoleAsync(owner, Roles.Admin);
                app.Logger.LogWarning("Granted Admin to {UserId} from Bootstrap:AdminEmail", owner.Id);
            }
        }
    }
}

if (config["Sentry:Dsn"] is { Length: > 0 }) app.Logger.LogInformation("Error reports go to Sentry");

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStaticFiles(); // wwwroot: the image share pages point at
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/health", async (AppDbContext db, CancellationToken ct) =>
    await db.Database.CanConnectAsync(ct)
        ? Results.Ok(new { status = "healthy", database = "ok" })
        : Results.Json(new { status = "unhealthy", database = "unreachable" }, statusCode: StatusCodes.Status503ServiceUnavailable));
app.MapControllers();

app.Run();

public partial class Program;
