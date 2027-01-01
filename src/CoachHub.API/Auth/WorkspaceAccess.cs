using System.Security.Claims;
using CoachHub.Application.Auth;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common.Localization;
using Microsoft.AspNetCore.Authorization;

namespace CoachHub.API.Auth;

/// <summary>
/// A request that changes nothing a coach would call their work, such as a calculation or marking messages read: it
/// keeps working while the coach's workspace, or that part of the client area, is read-only.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowedWhenReadOnlyAttribute : Attribute;

/// <summary>Part of the coach policies (P26): writing needs a plan that has not ended.</summary>
public sealed class WorkspaceAccessRequirement : IAuthorizationRequirement;

/// <summary>
/// Makes a coach's workspace read-only once their platform plan and its days of grace are over (D8): reading (GET, HEAD)
/// always works. Their clients follow through <see cref="SubscriptionAccessHandler"/>. The coach's own account
/// (<see cref="AuthPolicies.AnyRole"/>) is never restricted.
/// </summary>
public sealed class WorkspaceAccessHandler : AuthorizationHandler<WorkspaceAccessRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, WorkspaceAccessRequirement requirement)
    {
        if (context.Resource is not HttpContext http ||
            HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) ||
            http.GetEndpoint()?.Metadata.GetMetadata<AllowedWhenReadOnlyAttribute>() is not null ||
            !context.User.IsInRole(AuthRoles.Coach) ||
            !Guid.TryParse(context.User.FindFirstValue(AuthClaims.CoachId), out var coachId) ||
            await http.RequestServices.GetRequiredService<IWorkspaceLimits>().CanWriteAsync(coachId, http.RequestAborted))
        {
            context.Succeed(requirement);
            return;
        }
        context.Fail(new SubscriptionAccessFailure(this, Messages.Text("access.workspaceReadOnly", UiCulture.Current), "access.workspaceReadOnly"));
    }
}
