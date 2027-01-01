using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Habits;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Habits;

/// <summary>The habits a coach gives a client (P32), with the client's streaks, badges and recent days.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOnly)]
[Route(ApiRoutes.V1 + "/clients/{clientId:guid}/habits")]
public sealed class ClientHabitsController(HabitService habits) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<HabitResponse>> List(Guid clientId, CancellationToken cancellationToken) => habits.ListAsync(clientId, cancellationToken);

    [HttpPost]
    public Task<HabitResponse> Create(Guid clientId, HabitInput input, CancellationToken cancellationToken) =>
        habits.CreateAsync(clientId, input, cancellationToken);

    /// <summary>Changes the habit from today on; the kind and the first day stay as they are.</summary>
    [HttpPut("{id:guid}")]
    public Task<HabitResponse> Update(Guid clientId, Guid id, HabitInput input, CancellationToken cancellationToken) =>
        habits.UpdateAsync(clientId, id, input, cancellationToken);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid clientId, Guid id, CancellationToken cancellationToken)
    {
        await habits.DeleteAsync(clientId, id, cancellationToken);
        return NoContent();
    }
}
