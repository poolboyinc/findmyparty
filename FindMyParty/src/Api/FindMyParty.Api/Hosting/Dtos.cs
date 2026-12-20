using FindMyParty.Api.Parties;

namespace FindMyParty.Api.Hosting;

/// <summary>Body of POST /api/host-applications. Checked by HostApplicationService (400 invalid with `field`).</summary>
public class HostApplicationInput
{
    public string? VenueName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? Address { get; set; }
    public string? Role { get; set; }
    public string? Phone { get; set; }
    public string? Instagram { get; set; }
    public string? Nights { get; set; }
    public int? Capacity { get; set; }
    public string? Note { get; set; }
}

/// <summary>An application as its applicant sees it.</summary>
public class HostApplicationDto
{
    public Guid Id { get; set; }
    /// <summary>"pending", "approved" or "rejected".</summary>
    public string Status { get; set; } = default!;
    public string VenueName { get; set; } = default!;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string? Address { get; set; }
    public string CitySlug { get; set; } = default!;
    public string Role { get; set; } = default!;
    public string Phone { get; set; } = default!;
    public string? Instagram { get; set; }
    public string? Nights { get; set; }
    public int? Capacity { get; set; }
    public string? Note { get; set; }
    public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }

    public static T From<T>(HostApplication a) where T : HostApplicationDto, new() => new()
    {
        Id = a.Id, Status = a.Status, VenueName = a.VenueName, Latitude = a.Latitude, Longitude = a.Longitude, Address = a.Address,
        CitySlug = a.CitySlug, Role = a.Role, Phone = a.Phone, Instagram = a.Instagram, Nights = a.Nights, Capacity = a.Capacity,
        Note = a.Note, RejectReason = a.RejectReason, CreatedAt = a.CreatedAt, ReviewedAt = a.ReviewedAt,
    };
}

/// <summary>An application in the admin's list: who sent it, and the demo venues it could take over.</summary>
public class AdminHostApplicationDto : HostApplicationDto
{
    public ApplicantDto Applicant { get; set; } = default!;
    /// <summary>Demo venues within 300 m of the pin, nearest first, at most 5.</summary>
    public List<NearbyDemoVenueDto> NearbyDemoVenues { get; set; } = [];
}

/// <summary>`handle` is the user name; `displayName` the name shown (the handle when none was chosen).</summary>
public record ApplicantDto(Guid UserId, string Handle, string DisplayName, string Email);

public record NearbyDemoVenueDto(Guid Id, string VenueName, int DistanceM);

/// <summary>Body of POST /api/admin/host-applications/{id}/approve; empty, or a demo venue to hand over.</summary>
public class ApproveHostApplicationInput
{
    public Guid? ClaimVenueId { get; set; }
}

/// <summary>Body of the reject calls (an application, a party in review): 1–300 characters.</summary>
public class ReasonInput
{
    public string? Reason { get; set; }
}

/// <summary>GET /api/admin/users: someone to onboard by hand.</summary>
public record AdminUserDto(Guid UserId, string Handle, string DisplayName, string? Email, List<string> Roles);

/// <summary>A party waiting for review, with who sent it.</summary>
public class ReviewPartyResponse : HostPartyResponse
{
    public ReviewHostDto Host { get; set; } = default!;
}

public record ReviewHostDto(Guid UserId, string Handle, string? VenueName);
