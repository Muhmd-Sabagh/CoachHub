using System.Security.Claims;
using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Clients;

/// <summary>Handing a client over to another coach (P29, D7): what the coach offered, and what others offered them.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOnly)]
[Route(ApiRoutes.V1)]
public sealed class HandoversController(HandoverService handovers) : ControllerBase
{
    [HttpGet("handovers")]
    public Task<HandoversResponse> List(CancellationToken cancellationToken) => handovers.ListAsync(cancellationToken);

    [HttpPost("clients/{clientId:guid}/handover")]
    public Task<HandoverResponse> Offer(Guid clientId, HandoverOfferInput input, CancellationToken cancellationToken) =>
        handovers.OfferAsync(clientId, input, cancellationToken);

    [HttpDelete("clients/{clientId:guid}/handover")]
    public async Task<IActionResult> Cancel(Guid clientId, CancellationToken cancellationToken)
    {
        await handovers.CancelAsync(clientId, cancellationToken);
        return NoContent();
    }

    /// <summary>Accepts an offered client, who moves at once. Answers the client's ID.</summary>
    [HttpPost("handovers/{id:guid}/accept")]
    public async Task<HandoverAcceptedResponse> Accept(Guid id, CancellationToken cancellationToken) =>
        new(await handovers.AnswerAsCoachAsync(id, true, cancellationToken));

    [HttpPost("handovers/{id:guid}/decline")]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken)
    {
        await handovers.AnswerAsCoachAsync(id, false, cancellationToken);
        return NoContent();
    }
}

public sealed record HandoverAcceptedResponse(Guid ClientId);

/// <summary>
/// The signed-in client's answer to a handover. Never restricted by the subscription access rules: a client without a
/// running subscription decides about their coach too.
/// </summary>
[ApiController]
[Authorize(Policy = AuthPolicies.ClientOnly)]
[Route(ApiRoutes.V1 + "/me/handovers")]
public sealed class MyHandoversController(HandoverService handovers) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<MyHandoverResponse>> List(CancellationToken cancellationToken) => handovers.MineAsync(ClientId(), cancellationToken);

    [HttpPost("{id:guid}/accept")]
    public async Task<IActionResult> Accept(Guid id, CancellationToken cancellationToken)
    {
        await handovers.AnswerAsClientAsync(ClientId(), id, true, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/decline")]
    public async Task<IActionResult> Decline(Guid id, CancellationToken cancellationToken)
    {
        await handovers.AnswerAsClientAsync(ClientId(), id, false, cancellationToken);
        return NoContent();
    }

    private Guid ClientId() =>
        Guid.TryParse(User.FindFirstValue(AuthClaims.ClientId), out var id) && id != Guid.Empty
            ? id
            : throw new ForbiddenException("The account is not linked to a client.");
}
