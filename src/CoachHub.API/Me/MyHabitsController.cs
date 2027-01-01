using System.Security.Claims;
using CoachHub.API.Auth;
using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Habits;
using CoachHub.Domain.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Me;

/// <summary>The signed-in client's habits (P32): today's, the streaks and badges, and recording a day.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.ClientOnly)]
[Route(ApiRoutes.V1 + "/me/habits")]
[ClientFeature(ClientFeature.Progress)]
public sealed class MyHabitsController(HabitService habits) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<HabitResponse>> List(CancellationToken token) => habits.ListAsync(ClientId(), token);

    [HttpPut("{id:guid}/days/{date}")]
    public Task<HabitResponse> Record(Guid id, DateOnly date, HabitDayInput input, CancellationToken token) =>
        habits.RecordAsync(ClientId(), id, date, input, token);

    private Guid ClientId() =>
        Guid.TryParse(User.FindFirstValue(AuthClaims.ClientId), out var id) && id != Guid.Empty
            ? id
            : throw new ForbiddenException("The account is not linked to a client.");
}
