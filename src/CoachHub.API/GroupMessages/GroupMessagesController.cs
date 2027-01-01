using CoachHub.API.Common.Routing;
using CoachHub.Application.Auth;
using CoachHub.Application.Common.Models;
using CoachHub.Application.GroupMessages;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHub.API.GroupMessages;

/// <summary>One message to many of the coach's clients (P33), delivered into each client's own chat.</summary>
[ApiController]
[Authorize(Policy = AuthPolicies.CoachOnly)]
[Route(ApiRoutes.V1 + "/group-messages")]
public sealed class GroupMessagesController(GroupMessageService messages) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<GroupMessageResponse>> List([FromQuery] PagedRequest request, CancellationToken cancellationToken) =>
        messages.ListAsync(request, cancellationToken);

    /// <summary>Who it went to, and who has read it.</summary>
    [HttpGet("{id:guid}/recipients")]
    public Task<IReadOnlyList<GroupMessageRecipientResponse>> Recipients(Guid id, CancellationToken cancellationToken) =>
        messages.RecipientsAsync(id, cancellationToken);

    /// <summary>Accepts the message; the clients get it within seconds.</summary>
    [HttpPost]
    public async Task<ActionResult<GroupMessageResponse>> Send(GroupMessageInput input, CancellationToken cancellationToken) =>
        Accepted(await messages.SendAsync(input, cancellationToken));
}
