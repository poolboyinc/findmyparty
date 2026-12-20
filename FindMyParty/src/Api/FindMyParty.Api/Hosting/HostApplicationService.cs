using FindMyParty.Api.Cities;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Parties;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FindMyParty.Api.Hosting;

/// <summary>"Host on FindMyParty": a user applies for one venue, an admin approves (same account, Host role, a venue) or rejects.</summary>
public class HostApplicationService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    DemoVenueClaim claims,
    AdminAlerts alerts,
    HostMail mail,
    INotifier notifier,
    TimeProvider time,
    ILogger<HostApplicationService> logger)
{
    public const string FiledPush = "host_application_filed";
    public const string ApprovedPush = "host_application_approved";
    public const string RejectedPush = "host_application_rejected";
    /// <summary>How far from the pin a demo venue is offered to be taken over.</summary>
    public const double NearbyDemoKm = 0.3;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ── the applicant ──

    /// <summary>409 already_host, 409 application_pending, 400 invalid (with `field`), 400 name_not_allowed.</summary>
    public async Task<HostApplicationDto> ApplyAsync(Guid userId, HostApplicationInput input, CancellationToken ct)
    {
        var user = await users.FindByIdAsync(userId.ToString()) ?? throw ApiException.NotFound("Account");
        if (await users.IsInRoleAsync(user, Roles.Host))
            throw ApiException.Conflict("You already host on FindMyParty.", "already_host");
        if (await db.Set<HostApplication>().AnyAsync(a => a.UserId == userId && a.Status == HostApplication.Pending, ct))
            throw ApplicationPending();

        var application = await CheckedAsync(userId, input, ct);
        db.Set<HostApplication>().Add(application);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApplicationPending(); // two sent at once
        }

        await alerts.SendAsync(FiledPush, "New host application", $"{application.VenueName} wants to host. Review it in the admin host applications.",
            new { applicationId = application.Id }, except: userId);
        return HostApplicationDto.From<HostApplicationDto>(application);
    }

    private static ApiException ApplicationPending() =>
        ApiException.Conflict("Your application is waiting for review.", "application_pending");

    /// <summary>The user's latest application, or null.</summary>
    public async Task<HostApplicationDto?> MineAsync(Guid userId, CancellationToken ct)
    {
        var latest = await db.Set<HostApplication>().AsNoTracking().Where(a => a.UserId == userId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        return latest is null ? null : HostApplicationDto.From<HostApplicationDto>(latest);
    }

    private async Task<HostApplication> CheckedAsync(Guid userId, HostApplicationInput input, CancellationToken ct)
    {
        var venueName = Text(input.VenueName);
        if (venueName is null || venueName.Length is < 2 or > 80) throw Invalid("venueName", "The venue's name is 2 to 80 characters.");
        if (!NameFilter.IsAllowed(venueName)) throw NameFilter.NotAllowed();
        if (input.Latitude is not (>= -90 and <= 90) || input.Longitude is not (>= -180 and <= 180))
            throw Invalid("latitude", "Put the pin on the venue.");
        var address = Text(input.Address);
        if (address is { Length: > 200 }) throw Invalid("address", "The address is at most 200 characters.");
        var role = Text(input.Role)?.ToLowerInvariant();
        if (role is null || !HostApplication.ApplicantRoles.Contains(role)) throw Invalid("role", "Role is owner, manager or promoter.");
        var phone = Text(input.Phone);
        if (phone is null || phone.Length is < 6 or > 30 || !phone.All(c => char.IsAsciiDigit(c) || c is '+' or ' ' or '-' or '(' or ')')
            || phone.Count(char.IsAsciiDigit) < 6)
            throw Invalid("phone", "Add a phone number we can call.");
        var instagram = Text(input.Instagram?.Trim().TrimStart('@'));
        if (instagram is { Length: > 60 }) throw Invalid("instagram", "The Instagram name is at most 60 characters.");
        var nights = Text(input.Nights);
        if (nights is { Length: > 120 }) throw Invalid("nights", "Nights are at most 120 characters.");
        if (input.Capacity is { } capacity && capacity is < 1 or > 20000) throw Invalid("capacity", "Capacity is 1 to 20,000.");
        var note = Text(input.Note);
        if (note is { Length: > 500 }) throw Invalid("note", "The note is at most 500 characters.");

        var (lat, lng) = (input.Latitude!.Value, input.Longitude!.Value);
        return new HostApplication
        {
            Id = Guid.NewGuid(), UserId = userId, Status = HostApplication.Pending,
            VenueName = venueName, Latitude = lat, Longitude = lng, Address = address,
            CitySlug = await CityLookup.NearestAsync(db, lat, lng, ct),
            Role = role, Phone = phone, Instagram = instagram, Nights = nights, Capacity = input.Capacity, Note = note,
            CreatedAt = Now,
        };
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ApiException Invalid(string field, string title) => ApiException.Invalid(title).With("field", field);

    // ── the admin ──

    /// <summary>Waiting ones oldest first; the others newest first. At most 200.</summary>
    public async Task<List<AdminHostApplicationDto>> ListAsync(string? status, CancellationToken ct)
    {
        status = string.IsNullOrWhiteSpace(status) ? HostApplication.Pending : status.Trim().ToLowerInvariant();
        if (!HostApplication.Statuses.Contains(status)) throw ApiException.Invalid("Status is pending, approved or rejected.");

        var query = db.Set<HostApplication>().AsNoTracking().Where(a => a.Status == status);
        query = status == HostApplication.Pending ? query.OrderBy(a => a.CreatedAt) : query.OrderByDescending(a => a.CreatedAt);
        var applications = await query.Take(200).ToListAsync(ct);

        var userKeys = applications.Select(a => a.UserId.ToString()).Distinct().ToList();
        var applicants = await db.Users.AsNoTracking().Where(u => userKeys.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName, u.DisplayName, u.Email }).ToDictionaryAsync(u => u.Id, ct);

        var result = new List<AdminHostApplicationDto>(applications.Count);
        foreach (var a in applications)
        {
            var dto = HostApplicationDto.From<AdminHostApplicationDto>(a);
            var u = applicants.GetValueOrDefault(a.UserId.ToString());
            dto.Applicant = new ApplicantDto(a.UserId, u?.UserName ?? "", PersonName.Display(u?.DisplayName, u?.UserName), u?.Email ?? "");
            dto.NearbyDemoVenues = await NearbyDemoVenuesAsync(a.Latitude, a.Longitude, ct);
            result.Add(dto);
        }
        return result;
    }

    private async Task<List<NearbyDemoVenueDto>> NearbyDemoVenuesAsync(double lat, double lng, CancellationToken ct)
    {
        var (dLat, dLng) = Geo.Box(lat, NearbyDemoKm);
        var venues = await claims.DemoVenues().AsNoTracking()
            .Where(v => v.Latitude >= lat - dLat && v.Latitude <= lat + dLat && v.Longitude >= lng - dLng && v.Longitude <= lng + dLng)
            .Select(v => new { v.Id, v.VenueName, v.Latitude, v.Longitude }).ToListAsync(ct);
        return venues
            .Select(v => new NearbyDemoVenueDto(v.Id, v.VenueName, (int)Math.Round(Geo.DistanceKm(lat, lng, v.Latitude, v.Longitude) * 1000)))
            .Where(v => v.DistanceM <= NearbyDemoKm * 1000)
            .OrderBy(v => v.DistanceM).ThenBy(v => v.VenueName)
            .Take(5).ToList();
    }

    /// <summary>
    /// 404 not_found, 409 application_closed (not pending), 409 already_host (the person runs a venue already),
    /// 400 not_a_demo_venue (claimVenueId is not a demo venue).
    /// </summary>
    public async Task ApproveAsync(Guid adminId, Guid id, Guid? claimVenueId, CancellationToken ct)
    {
        var application = await PendingAsync(id, ct);
        var key = application.UserId.ToString();
        var user = await users.FindByIdAsync(key) ?? throw ApiException.NotFound("Applicant");
        if (await db.VenueProfiles.AnyAsync(v => v.UserId == key, ct))
            throw ApiException.Conflict("This person already runs a venue.", "already_host");
        if (claimVenueId is { } venueId && !await claims.DemoVenues().AnyAsync(v => v.Id == venueId, ct))
            throw ApiException.Invalid("That venue is not a demo venue.", "not_a_demo_venue");

        // The demo's parties, signs and door logins go first: cancelling a party runs its own transaction.
        if (claimVenueId is { } claimed) await claims.ClearAsync(claimed, ct);

        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = Now;
        // Only one admin's decision counts, even if two arrive together.
        var taken = await db.Set<HostApplication>().Where(a => a.Id == id && a.Status == HostApplication.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, HostApplication.Approved), ct);
        if (taken == 0) throw Closed();

        VenueProfile venue;
        if (claimVenueId is { } claimId)
        {
            venue = await db.VenueProfiles.FirstAsync(v => v.Id == claimId, ct);
            venue.UserId = key;
            venue.VenueName = application.VenueName;
            if (application.Address is { } address) venue.Address = address;
        }
        else
        {
            venue = new VenueProfile
            {
                Id = Guid.NewGuid(), UserId = key, VenueName = application.VenueName, Address = application.Address ?? "",
                Latitude = application.Latitude, Longitude = application.Longitude, CitySlug = application.CitySlug,
            };
            db.VenueProfiles.Add(venue);
        }
        await db.SaveChangesAsync(ct);

        await db.Set<HostApplication>().Where(a => a.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.ReviewedAt, now)
            .SetProperty(a => a.ReviewedByUserId, adminId)
            .SetProperty(a => a.VenueId, venue.Id)
            .SetProperty(a => a.ClaimedVenueId, claimVenueId), ct);

        user = (await users.FindByIdAsync(key))!;
        if (!await users.IsInRoleAsync(user, Roles.Host))
        {
            var added = await users.AddToRoleAsync(user, Roles.Host);
            if (!added.Succeeded) throw new InvalidOperationException("Host role: " + string.Join("; ", added.Errors.Select(e => e.Description)));
        }
        await tx.CommitAsync(ct);
        logger.LogInformation("Host application {ApplicationId} approved; venue {VenueId}{Claimed}", id, venue.Id, claimVenueId is null ? "" : " (demo venue handed over)");

        await mail.ApprovedAsync(user.Email, application.VenueName);
        await PushAsync(application.UserId, ApprovedPush, "You're in", $"{application.VenueName} is on FindMyParty. Open Me → Switch to host.",
            new { applicationId = id, venueId = venue.Id });
    }

    /// <summary>404 not_found, 409 application_closed, 400 invalid (reason 1–300 characters).</summary>
    public async Task RejectAsync(Guid adminId, Guid id, string? reason, CancellationToken ct)
    {
        var why = Reason(reason);
        var application = await PendingAsync(id, ct);
        var now = Now;
        var taken = await db.Set<HostApplication>().Where(a => a.Id == id && a.Status == HostApplication.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, HostApplication.Rejected)
                .SetProperty(a => a.RejectReason, why)
                .SetProperty(a => a.ReviewedAt, now)
                .SetProperty(a => a.ReviewedByUserId, adminId), ct);
        if (taken == 0) throw Closed();

        var email = await db.Users.Where(u => u.Id == application.UserId.ToString()).Select(u => u.Email).FirstOrDefaultAsync(ct);
        await mail.RejectedAsync(email, application.VenueName, why);
        await PushAsync(application.UserId, RejectedPush, "About your host application", why, new { applicationId = id });
    }

    /// <summary>A reason for turning something down: 1–300 characters, else 400 invalid.</summary>
    public static string Reason(string? reason)
    {
        var why = Text(reason);
        if (why is null || why.Length > 300) throw Invalid("reason", "Give a reason of at most 300 characters.");
        return why;
    }

    private async Task<HostApplication> PendingAsync(Guid id, CancellationToken ct)
    {
        var application = await db.Set<HostApplication>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct)
                          ?? throw ApiException.NotFound("Application");
        if (application.Status != HostApplication.Pending) throw Closed();
        return application;
    }

    private static ApiException Closed() => ApiException.Conflict("This application was already decided.", "application_closed");

    private async Task PushAsync(Guid userId, string type, string title, string body, object data)
    {
        try
        {
            await notifier.SendAsync(new Push([userId], type, title, body, data), CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not push {Type} to {UserId}", type, userId);
        }
    }

    // ── finding someone to onboard by hand ──

    /// <summary>Email, user name or shown name containing the text (case-insensitive, 2+ characters). At most 20.</summary>
    public async Task<List<AdminUserDto>> SearchUsersAsync(string? q, CancellationToken ct)
    {
        var text = (q ?? "").Trim().TrimStart('@').Trim();
        if (text.Length < 2) throw ApiException.Invalid("Type at least 2 characters.", "query_too_short");
        if (text.Length > 100) text = text[..100];
        var pattern = "%" + text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var upper = text.ToUpperInvariant();

        var found = await db.Users.AsNoTracking()
            .Where(u => EF.Functions.ILike(u.Email!, pattern, "\\") || EF.Functions.ILike(u.UserName!, pattern, "\\")
                        || (u.DisplayName != null && EF.Functions.ILike(u.DisplayName, pattern, "\\")))
            .OrderBy(u => u.NormalizedEmail == upper || u.NormalizedUserName == upper ? 0 : 1)
            .ThenBy(u => u.NormalizedUserName)
            .Take(20)
            .Select(u => new { u.Id, u.UserName, u.DisplayName, u.Email })
            .ToListAsync(ct);

        var ids = found.Select(u => u.Id).ToList();
        var roles = (await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ids.Contains(ur.UserId)
            select new { ur.UserId, r.Name }).ToListAsync(ct))
            .ToLookup(x => x.UserId, x => x.Name!);

        return found.Select(u => new AdminUserDto(Guid.Parse(u.Id), u.UserName ?? "", PersonName.Display(u.DisplayName, u.UserName), u.Email,
            roles[u.Id].OrderBy(r => r, StringComparer.Ordinal).ToList())).ToList();
    }
}
