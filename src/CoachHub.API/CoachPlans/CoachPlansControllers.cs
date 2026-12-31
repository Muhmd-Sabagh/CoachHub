using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.CoachPlans;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.CoachPlans;

/// <summary>The plans the platform sells to coaches (D8).</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.AdminOnly)]
[Route(ApiRoutes.V1 + "/admin/plans")]
public sealed class PlatformPlansController(CoachPlanService service) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<PlatformPlanResponse>> List(CancellationToken cancellationToken) => service.ListPlansAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<PlatformPlanResponse>> Create(PlatformPlanInput input, CancellationToken cancellationToken) =>
        CreatedAtAction(nameof(List), await service.CreatePlanAsync(input, cancellationToken));

    /// <summary>Changes new sales only; coaches keep the terms they have.</summary>
    [HttpPut("{id:guid}")]
    public Task<PlatformPlanResponse> Update(Guid id, PlatformPlanInput input, CancellationToken cancellationToken) =>
        service.UpdatePlanAsync(id, input, cancellationToken);
}

/// <summary>A coach's plan and the payments the administrator records by hand (D8).</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.AdminOnly)]
[Route(ApiRoutes.V1 + "/admin/coaches/{coachId:guid}/plan")]
public sealed class CoachSubscriptionsController(CoachPlanService service) : ControllerBase
{
    [HttpGet]
    public Task<CoachPlanResponse> Get(Guid coachId, CancellationToken cancellationToken) => service.GetAsync(coachId, cancellationToken);

    [HttpPut]
    public Task<CoachPlanResponse> Set(Guid coachId, CoachSubscriptionInput input, CancellationToken cancellationToken) =>
        service.SetSubscriptionAsync(coachId, input, cancellationToken);

    [HttpPost("payments")]
    public Task<CoachPlanResponse> Pay(Guid coachId, CoachPaymentInput input, CancellationToken cancellationToken) =>
        service.RecordPaymentAsync(coachId, input, cancellationToken);

    /// <summary>Takes back a payment recorded by mistake; it stays in the list, marked voided.</summary>
    [HttpPost("payments/{paymentId:guid}/void")]
    public Task<CoachPlanResponse> Void(Guid coachId, Guid paymentId, VoidCoachPaymentInput input, CancellationToken cancellationToken) =>
        service.VoidPaymentAsync(coachId, paymentId, input, cancellationToken);
}

/// <summary>The signed-in coach's own plan, use and payments.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOnly)]
[Route(ApiRoutes.V1 + "/me/plan")]
public sealed class MyPlanController(CoachPlanService service) : ControllerBase
{
    [HttpGet]
    public Task<CoachPlanResponse> Get(CancellationToken cancellationToken) => service.MineAsync(cancellationToken);
}
