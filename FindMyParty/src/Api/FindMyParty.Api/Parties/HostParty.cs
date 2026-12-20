namespace FindMyParty.Api.Parties;

/// <summary>A party as its host sees it (GET /api/parties/mine), built from a loaded party.</summary>
public static class HostParty
{
    public static T Fill<T>(T r, Party p, List<PartyActDto> acts) where T : HostPartyResponse
    {
        r.Id = p.Id;
        r.Title = p.Title;
        r.Description = p.Description;
        r.Price = p.Price;
        r.Capacity = p.Capacity;
        r.TicketsSold = p.TicketsSold;
        r.StartsAt = p.StartsAt;
        r.EndsAt = p.EndsAt;
        r.Latitude = p.Latitude;
        r.Longitude = p.Longitude;
        r.Status = p.Status.ToString();
        r.ImageUrl = p.ImageUrl;
        r.Revenue = p.TicketsSold * p.Price;
        r.Genre = p.Genre;
        r.PerformerName = p.PerformerName;
        r.PerformerType = p.PerformerType;
        r.Featured = p.Featured;
        r.AgeLimit = p.AgeLimit;
        r.HoldMinutes = p.HoldMinutes;
        r.Acts = acts;
        r.LineupText = Lineup.Text(acts, p.PerformerName);
        return r;
    }
}
