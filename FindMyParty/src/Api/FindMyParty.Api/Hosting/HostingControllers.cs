using FindMyParty.Api.Common;
using FindMyParty.Api.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FindMyParty.Api.Hosting;

/// <summary>"Host on FindMyParty": the applicant's side.</summary>
[ApiController]
[Authorize]
[Route("api/host-applications")]
public class HostApplicationsController(HostApplicationService applications) : ControllerBase
{
    /// <summary>201 with the application. 409 already_host / application_pending, 400 invalid / name_not_allowed.</summary>
    [HttpPost]
    public async Task<ActionResult<HostApplicationDto>> Apply([FromBody] HostApplicationInput input, CancellationToken ct)
    {
        var application = await applications.ApplyAsync(User.UserId(), input, ct);
        return StatusCode(StatusCodes.Status201Created, application);
    }

    /// <summary>The latest application of the signed-in user; 204 when they never applied.</summary>
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct) =>
        await applications.MineAsync(User.UserId(), ct) is { } mine ? Ok(mine) : NoContent();
}

/// <summary>The platform admin: host applications, finding a user to onboard by hand, and new hosts' parties.</summary>
[ApiController]
[Authorize(Roles = Roles.Admin)]
[Route("api/admin")]
public class AdminHostingController(HostApplicationService applications, PartyReview review) : ControllerBase
{
    [HttpGet("host-applications")]
    public Task<List<AdminHostApplicationDto>> Applications([FromQuery] string? status, CancellationToken ct) => applications.ListAsync(status, ct);

    [HttpPost("host-applications/{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ApproveHostApplicationInput? input, CancellationToken ct)
    {
        await applications.ApproveAsync(User.UserId(), id, input?.ClaimVenueId, ct);
        return NoContent();
    }

    [HttpPost("host-applications/{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        await applications.RejectAsync(User.UserId(), id, input.Reason, ct);
        return NoContent();
    }

    /// <summary>Email, user name or shown name containing `q` (2+ characters), at most 20, with their roles.</summary>
    [HttpGet("users")]
    public Task<List<AdminUserDto>> Users([FromQuery] string? q, CancellationToken ct) => applications.SearchUsersAsync(q, ct);

    [HttpGet("parties/review")]
    public Task<List<ReviewPartyResponse>> PartiesInReview(CancellationToken ct) => review.ListAsync(ct);

    [HttpPost("parties/{id:guid}/approve")]
    public async Task<IActionResult> ApproveParty(Guid id, CancellationToken ct)
    {
        await review.ApproveAsync(id, ct);
        return NoContent();
    }

    [HttpPost("parties/{id:guid}/reject")]
    public async Task<IActionResult> RejectParty(Guid id, [FromBody] ReasonInput input, CancellationToken ct)
    {
        await review.RejectAsync(id, input.Reason, ct);
        return NoContent();
    }
}
