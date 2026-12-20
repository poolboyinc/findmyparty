using FindMyParty.Api.Bookings;
using FindMyParty.Api.Cities;
using FindMyParty.Api.Common;
using FindMyParty.Api.Data;
using FindMyParty.Api.Hosting;
using FindMyParty.Api.Identity;
using FindMyParty.Api.Storage;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FindMyParty.Api.Parties;

[ApiController]
[Route("api/parties")]
public class PartiesController(AppDbContext db, IImageStorage images, PartyReader reader, PassService passes, Enrichers enrich,
    PartyReview review, PartyCancellation cancellation, TimeProvider time) : ControllerBase
{
    [Authorize(Roles = Roles.Host)]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PartyRequest request)
    {
        var hostId = User.UserIdString();
        var venueId = await db.VenueProfiles.Where(v => v.UserId == hostId).Select(v => (Guid?)v.Id).FirstOrDefaultAsync();
        var party = new Party(User.UserId(), venueId, request);
        if (request.Acts is not null)
        {
            var acts = Lineup.Check(party, request.Acts);
            db.Set<PartyAct>().AddRange(acts);
            party.SetHeadliner(acts.FirstOrDefault()?.Name, acts.FirstOrDefault()?.Role);
        }
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetById), new { id = party.Id }, new { id = party.Id });
    }

    [Authorize(Roles = Roles.Host)]
    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] PartyRequest request)
    {
        var party = await OwnedPartyAsync(id);
        // A party waiting for review can still be changed; it stays in review and the admin sees the new version.
        if (party.Status is not (PartyStatus.Draft or PartyStatus.InReview)) return BadRequest("Only draft parties can be edited.");
        party.Update(request);

        await using var tx = await db.Database.BeginTransactionAsync();
        if (request.Acts is not null)
        {
            await Lineup.ReplaceAsync(db, party, Lineup.Check(party, request.Acts));
        }
        else
        {
            // The line-up stays as it was: it must still fit the new hours, and its first act stays the performer.
            var kept = await db.Set<PartyAct>().AsNoTracking().Where(a => a.PartyId == id).OrderBy(a => a.Order).ToListAsync();
            if (kept.Count > 0)
                await Lineup.ReplaceAsync(db, party, Lineup.Check(party, kept.Select(a => new PartyActInput(a.Name, a.Role, a.StartsAt)).ToList()));
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return NoContent();
    }

    /// <summary>The line-up, replaced whole. Allowed on a draft or a published party that has not ended.</summary>
    [Authorize(Roles = Roles.Host)]
    [HttpPut("{id:guid}/acts")]
    public async Task<IActionResult> SetActs(Guid id, [FromBody] SetActsRequest request, CancellationToken ct)
    {
        var party = await OwnedPartyAsync(id);
        if (party.Status is not (PartyStatus.Draft or PartyStatus.Published or PartyStatus.InReview))
            throw ApiException.Conflict("This party was cancelled.", "party_cancelled");
        if (party.EndsAt <= time.GetUtcNow().UtcDateTime)
            throw ApiException.Conflict("This party is over.", "party_over");

        var acts = Lineup.Check(party, request.Acts ?? []);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lineup.ReplaceAsync(db, party, acts, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Publishes a draft that has not started (400 party_not_publishable otherwise). A new host's party goes to review
    /// instead (status "InReview": only its host and the admins see it) until PartyReview.TrustedAfter of theirs were
    /// approved. Answers the party as GET /api/parties/mine shows it, so the app sees which of the two happened.
    /// </summary>
    [Authorize(Roles = Roles.Host)]
    [HttpPost("{id:guid}/publish")]
    public async Task<ActionResult<HostPartyResponse>> Publish(Guid id, CancellationToken ct)
    {
        var party = await OwnedPartyAsync(id);
        await review.PublishAsync(party, ct);
        var acts = (await Lineup.ForAsync(db, [party.Id], ct)).GetValueOrDefault(party.Id) ?? [];
        return Ok(HostParty.Fill(new HostPartyResponse(), party, acts));
    }

    /// <summary>
    /// Cancels a draft or published party that has not ended (409 party_cancelled / party_over otherwise). Bookings with
    /// nobody inside are cancelled; their guests get a party_cancelled push.
    /// </summary>
    [Authorize(Roles = Roles.Host)]
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var party = await OwnedPartyAsync(id);
        await cancellation.CancelAsync(party, ct);
        return NoContent();
    }

    [Authorize(Roles = Roles.Host)]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var party = await OwnedPartyAsync(id);
        if (party.Status is not (PartyStatus.Draft or PartyStatus.InReview)) return BadRequest("Only draft parties can be deleted.");
        party.Delete();
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = Roles.Host)]
    [HttpGet("mine")]
    public async Task<IActionResult> GetMine()
    {
        var hostId = User.UserId();
        var parties = await db.Parties
            .Where(p => p.HostId == hostId && !p.IsDeleted && p.Status != PartyStatus.Cancelled)
            .OrderByDescending(p => p.StartsAt)
            .Select(p => new HostPartyResponse
            {
                Id = p.Id,
                Title = p.Title,
                Description = p.Description,
                Price = p.Price,
                Capacity = p.Capacity,
                TicketsSold = p.TicketsSold,
                StartsAt = p.StartsAt,
                EndsAt = p.EndsAt,
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                Status = p.Status.ToString(),
                ImageUrl = p.ImageUrl,
                // Exact only while price cannot change after publishing and there are no discounts.
                Revenue = p.TicketsSold * p.Price,
                Genre = p.Genre,
                PerformerName = p.PerformerName,
                PerformerType = p.PerformerType,
                Featured = p.Featured,
                AgeLimit = p.AgeLimit,
                HoldMinutes = p.HoldMinutes
            })
            .ToListAsync();
        var acts = await Lineup.ForAsync(db, parties.Select(p => p.Id).ToList());
        foreach (var p in parties)
        {
            p.Acts = acts.GetValueOrDefault(p.Id) ?? [];
            p.LineupText = Lineup.Text(p.Acts, p.PerformerName);
        }
        return Ok(parties);
    }

    /// <summary>
    /// Published parties that have not ended, soonest first. `city` keeps the parties of that city's venues.
    /// Pass lat, lng and radiusKm together to get only parties within that distance.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] string? city,
        [FromQuery] double? lat,
        [FromQuery] double? lng,
        [FromQuery] double? radiusKm,
        [FromQuery] DateOnly? date,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = reader.Open();
        var slug = await CityLookup.RequireAsync(db, city, ct);
        if (slug is not null)
            query = query.Where(p => db.VenueProfiles.Any(v => v.Id == p.VenueId && v.CitySlug == slug));
        if (date is { } night)
        {
            // The city's night of that date (CityClock): from 06:00 to 06:00 the next morning, in the city's time.
            // A party belongs to it if it starts in it, or started earlier and is still on at noon of that date.
            var nightStart = CityClock.Utc(night.ToDateTime(new TimeOnly(CityClock.NightEndsAtHour, 0)), slug);
            var nightEnd = CityClock.Utc(night.AddDays(1).ToDateTime(new TimeOnly(CityClock.NightEndsAtHour, 0)), slug);
            var noon = CityClock.Utc(night.ToDateTime(new TimeOnly(12, 0)), slug);
            query = query.Where(p => (p.StartsAt >= nightStart && p.StartsAt < nightEnd) || (p.StartsAt < nightStart && p.EndsAt > noon));
        }
        if (lat is { } lat0 && lng is { } lng0 && radiusKm is > 0)
        {
            // A cheap box first (plain comparisons), then the exact great-circle distance.
            var (dLat, dLng) = Geo.Box(lat0, radiusKm.Value);
            var r = radiusKm.Value;
            const double toRad = Geo.ToRad;
            query = query
                .Where(p => p.Latitude >= lat0 - dLat && p.Latitude <= lat0 + dLat && p.Longitude >= lng0 - dLng && p.Longitude <= lng0 + dLng)
                .Where(p => 6371 * 2 * Math.Asin(Math.Sqrt(
                    Math.Pow(Math.Sin((p.Latitude - lat0) * toRad / 2), 2) +
                    Math.Cos(lat0 * toRad) * Math.Cos(p.Latitude * toRad) * Math.Pow(Math.Sin((p.Longitude - lng0) * toRad / 2), 2))) <= r);
        }

        var parties = await reader.ToResponsesAsync(query.OrderBy(p => p.StartsAt).ThenBy(p => p.Id).Skip((page - 1) * pageSize).Take(pageSize), ct);
        await enrich.PartiesAsync(parties, User.OptionalUserId(), ct); // other features add their fields here; keep this call
        return Ok(parties);
    }

    /// <summary>The night in numbers, for the party's host.</summary>
    [Authorize(Roles = Roles.Host)]
    [HttpGet("{id:guid}/live")]
    public async Task<IActionResult> Live(Guid id, CancellationToken ct) => Ok(await passes.LiveAsync(User.UserId(), id, ct));

    /// <summary>A party's details. Drafts are visible to their host only; a party in review to its host and the admins.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var p = await db.Parties.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (p == null) return NotFound();
        var isHost = User.Identity?.IsAuthenticated == true && p.HostId == User.UserId();
        if (p.Status == PartyStatus.Draft && !isHost) return NotFound();
        if (p.Status == PartyStatus.InReview && !isHost && !User.IsInRole(Roles.Admin)) return NotFound();

        var venue = p.VenueId == null ? null
            : await db.VenueProfiles.AsNoTracking().Where(v => v.Id == p.VenueId).Select(v => new { v.VenueName, v.CitySlug, v.Area, v.Address }).FirstOrDefaultAsync(ct);
        var (crowdLevel, crowdSource) = Crowd.Of(p.TicketsSold, await reader.CheckedInAsync(p.Id, ct));
        var acts = (await Lineup.ForAsync(db, [p.Id], ct)).GetValueOrDefault(p.Id) ?? [];
        var party = new PartyDetailResponse
        {
            Id = p.Id,
            Title = p.Title,
            Description = p.Description,
            Price = p.Price,
            Capacity = p.Capacity,
            TicketsSold = p.TicketsSold,
            StartsAt = p.StartsAt,
            EndsAt = p.EndsAt,
            Latitude = p.Latitude,
            Longitude = p.Longitude,
            IsSoldOut = p.TicketsSold >= p.Capacity,
            ImageUrl = p.ImageUrl,
            VenueId = p.VenueId,
            VenueName = venue?.VenueName,
            Genre = p.Genre,
            PerformerName = p.PerformerName,
            PerformerType = p.PerformerType,
            CrowdLevel = crowdLevel,
            CrowdSource = crowdSource,
            City = venue?.CitySlug,
            VenueArea = venue?.Area,
            VenueAddress = venue?.Address,
            AgeLimit = p.AgeLimit,
            HoldMinutes = p.HoldMinutes,
            Acts = acts,
            LineupText = Lineup.Text(acts, p.PerformerName)
        };
        await enrich.PartyAsync(party, User.OptionalUserId(), ct); // other features add their fields here; keep this call
        return Ok(party);
    }

    [HttpGet("{id:guid}/availability")]
    public async Task<IActionResult> GetAvailability(Guid id)
    {
        var p = await db.Parties.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted && x.Status != PartyStatus.Draft && x.Status != PartyStatus.InReview);
        if (p == null) return NotFound();

        return Ok(new
        {
            remainingCapacity = p.Capacity - p.TicketsSold,
            isSoldOut = p.TicketsSold >= p.Capacity,
            pricePerTicket = p.Price,
            endsAt = p.EndsAt
        });
    }

    [Authorize(Roles = Roles.Host)]
    [HttpPost("{id:guid}/image")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<IActionResult> UploadImage(Guid id, IFormFile? file, CancellationToken ct)
    {
        var party = await OwnedPartyAsync(id);
        if (!images.IsConfigured) throw StorageOff();

        // Decoded and drawn again: no EXIF (GPS) survives, and the size is capped.
        var (content, kind) = await ImageCleaner.ReadAsync(file, ct);
        await using var _ = content;
        // A fresh name per upload: nothing is overwritten and cached copies never go stale.
        var imageUrl = await images.UploadAsync(content, $"parties/{id}/{Guid.NewGuid():N}{kind.Extension}", kind.ContentType, ct);
        party.SetImageUrl(imageUrl);
        await db.SaveChangesAsync(ct);
        return Ok(new { imageUrl });
    }

    /// <summary>No image storage is set up: 503 storage_off. Everything else still works.</summary>
    public static ApiException StorageOff() =>
        new(StatusCodes.Status503ServiceUnavailable, "Images cannot be uploaded yet. Everything else was saved.", "storage_off");

    /// <summary>The party, if it exists and belongs to the signed-in host.</summary>
    private async Task<Party> OwnedPartyAsync(Guid id)
    {
        var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == id && !p.IsDeleted) ?? throw ApiException.NotFound("Party");
        if (party.HostId != User.UserId()) throw ApiException.Forbidden();
        return party;
    }
}
