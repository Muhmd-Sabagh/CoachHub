using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Automations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Automations;

/// <summary>A coach's automatic steps (P31), and the clients who are on them.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOnly)]
[Route(ApiRoutes.V1)]
public sealed class AutomationsController(AutomationService automations) : ControllerBase
{
    [HttpGet("automations")]
    public Task<IReadOnlyList<AutomationResponse>> List(CancellationToken cancellationToken) => automations.ListAsync(cancellationToken);

    [HttpPost("automations")]
    public Task<AutomationResponse> Create(AutomationInput input, CancellationToken cancellationToken) => automations.CreateAsync(input, cancellationToken);

    [HttpPut("automations/{id:guid}")]
    public Task<AutomationResponse> Update(Guid id, AutomationInput input, CancellationToken cancellationToken) =>
        automations.UpdateAsync(id, input, cancellationToken);

    [HttpDelete("automations/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await automations.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpGet("clients/{clientId:guid}/automations")]
    public Task<IReadOnlyList<AutomationRunResponse>> Runs(Guid clientId, CancellationToken cancellationToken) =>
        automations.RunsAsync(clientId, cancellationToken);

    /// <summary>Puts the client on the steps; those due at once have run when it answers.</summary>
    [HttpPost("clients/{clientId:guid}/automations")]
    public async Task<IActionResult> Start(Guid clientId, AutomationStartInput input, CancellationToken cancellationToken)
    {
        await automations.StartAsync(clientId, input, cancellationToken);
        return NoContent();
    }

    [HttpPost("clients/{clientId:guid}/automations/{runId:guid}/stop")]
    public async Task<IActionResult> Stop(Guid clientId, Guid runId, CancellationToken cancellationToken)
    {
        await automations.StopAsync(clientId, runId, cancellationToken);
        return NoContent();
    }

    [HttpPost("clients/{clientId:guid}/automations/{runId:guid}/steps/{stepId:guid}/skip")]
    public async Task<IActionResult> Skip(Guid clientId, Guid runId, Guid stepId, CancellationToken cancellationToken)
    {
        await automations.SkipAsync(clientId, runId, stepId, cancellationToken);
        return NoContent();
    }

    /// <summary>Tries a failed step again, at once.</summary>
    [HttpPost("clients/{clientId:guid}/automations/{runId:guid}/steps/{stepId:guid}/retry")]
    public async Task<IActionResult> Retry(Guid clientId, Guid runId, Guid stepId, CancellationToken cancellationToken)
    {
        await automations.RetryAsync(clientId, runId, stepId, cancellationToken);
        return NoContent();
    }
}
