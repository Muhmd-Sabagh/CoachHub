using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Dashboards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.Dashboards;

/// <summary>The coach dashboard (§38), with revenue (D6), and the administrator dashboard (§48), with counts and platform revenue (P25, P26).</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOrAdmin)]
[Route(ApiRoutes.V1 + "/dashboard")]
public sealed class DashboardController(DashboardService dashboards) : ControllerBase
{
    /// <summary>The coach's clients, review queue, check-ins, expired programs, recent activity and revenue.</summary>
    [HttpGet("coach")]
    [Authorize(Policy = AuthPolicies.CoachOnly)]
    public Task<CoachDashboard> Coach([FromQuery] DashboardQuery query, CancellationToken token) => dashboards.CoachAsync(query, token);

    /// <summary>Platform counts: coaches, clients, users, storage, activity and usage. No client names, and no money but what coaches pay the platform.</summary>
    [HttpGet("admin")]
    [Authorize(Policy = AuthPolicies.AdminOnly)]
    public Task<AdminDashboard> Admin([FromQuery] DashboardQuery query, CancellationToken token) => dashboards.AdminAsync(query, token);
}
