namespace FindMyParty.Api.Parties;

public enum PartyStatus
{
    Draft = 0,
    Published = 1,
    Cancelled = 2,
    /// <summary>No longer set. "Sold out" is derived from TicketsSold and Capacity. Kept so stored values stay readable.</summary>
    SoldOut = 3
}

public class Party
{
    public Guid Id { get; private set; }
    public Guid HostId { get; private set; }
    /// <summary>The host's venue at the time the party was created.</summary>
    public Guid? VenueId { get; private set; }
    public string Title { get; private set; } = null!;
    public string Description { get; private set; } = null!;
    public decimal Price { get; private set; }
    public int Capacity { get; private set; }
    /// <summary>Spots held by active bookings. Changed only by the booking code, atomically in the database.</summary>
    public int TicketsSold { get; private set; }
    public DateTime StartsAt { get; private set; }
    public DateTime EndsAt { get; private set; }
    public double Latitude { get; private set; }
    public double Longitude { get; private set; }
    public string? ImageUrl { get; private set; }
    public string? Genre { get; private set; }
    public string? PerformerName { get; private set; }
    public string? PerformerType { get; private set; }
    /// <summary>Set by FindMyParty, never by the host.</summary>
    public bool Featured { get; private set; }
    public PartyStatus Status { get; private set; }
    public bool IsDeleted { get; private set; }
    /// <summary>Youngest age let in: 16, 18 or 21; null for no limit.</summary>
    public int? AgeLimit { get; private set; }
    /// <summary>How long after the start a pass is held for its guest.</summary>
    public int HoldMinutes { get; private set; } = DefaultHoldMinutes;

    public const int DefaultHoldMinutes = 90;

    protected Party() { }

    public Party(Guid hostId, Guid? venueId, PartyRequest r) : this(Guid.NewGuid(), hostId, venueId, r) { }

    /// <summary>With an id chosen by the caller: demo data finds the same row again on the next run.</summary>
    internal Party(Guid id, Guid hostId, Guid? venueId, PartyRequest r)
    {
        Id = id;
        HostId = hostId;
        VenueId = venueId;
        Status = PartyStatus.Draft;
        Apply(r);
    }

    public void Update(PartyRequest r)
    {
        if (Status != PartyStatus.Draft) throw new InvalidOperationException("Only draft parties can be edited.");
        Apply(r);
    }

    private void Apply(PartyRequest r)
    {
        Title = r.Title;
        Description = r.Description;
        Price = r.Price;
        Capacity = r.Capacity;
        StartsAt = Utc(r.StartsAt);
        EndsAt = Utc(r.EndsAt);
        Latitude = r.Latitude;
        Longitude = r.Longitude;
        Genre = r.Genre;
        PerformerName = r.PerformerName;
        PerformerType = r.PerformerType;
        AgeLimit = r.AgeLimit;
        HoldMinutes = r.HoldMinutes ?? DefaultHoldMinutes;
    }

    /// <summary>The line-up's first act stands in for the performer, so everything that reads these two fields keeps working.</summary>
    public void SetHeadliner(string? name, string? role)
    {
        PerformerName = name;
        PerformerType = role;
    }

    public void SetAgeLimit(int? ageLimit) => AgeLimit = ageLimit;

    public void Publish(DateTime? now = null)
    {
        if (Status != PartyStatus.Draft) throw new InvalidOperationException("Party must be draft to publish.");
        if (StartsAt <= (now ?? DateTime.UtcNow)) throw new InvalidOperationException("Party must start in the future.");
        Status = PartyStatus.Published;
    }

    /// <summary>Publishes without the "must start in the future" rule. For demo data, which needs parties that are already on.</summary>
    internal void PublishNow() => Status = PartyStatus.Published;

    /// <summary>Only a draft or a published party can be cancelled (PartyCancellation also checks it has not ended).</summary>
    public void Cancel()
    {
        if (Status is not (PartyStatus.Draft or PartyStatus.Published)) throw new InvalidOperationException("Only a draft or published party can be cancelled.");
        Status = PartyStatus.Cancelled;
    }
    public void Delete() => IsDeleted = true;

    /// <summary>
    /// A time as the database keeps it (UTC). One sent with an offset arrives as Local and is converted; one without any
    /// zone is taken as UTC, as Lineup does with set times.
    /// </summary>
    public static DateTime Utc(DateTime at) => at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);
    public void SetImageUrl(string? imageUrl) => ImageUrl = imageUrl;
}
