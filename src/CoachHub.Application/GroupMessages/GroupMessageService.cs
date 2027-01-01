using CoachHub.Application.Coaches;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Domain.Chat;
using CoachHub.Domain.GroupMessages;

namespace CoachHub.Application.GroupMessages;

/// <summary>
/// One message to many clients (§66, P33). Sending stores who it goes to; <see cref="GroupMessageSender"/> then writes it
/// into each client's chat in the background, so a long list neither keeps the coach waiting nor stops half-way.
/// </summary>
public sealed class GroupMessageService(
    IGroupMessageRepository repository, CoachOwnership ownership, IGroupMessageSignal signal, TimeProvider timeProvider)
{
    public Task<PagedResult<GroupMessageResponse>> ListAsync(PagedRequest request, CancellationToken cancellationToken) =>
        repository.ListAsync(request.Normalize(), cancellationToken);

    public async Task<IReadOnlyList<GroupMessageRecipientResponse>> RecipientsAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!await repository.ExistsAsync(id, cancellationToken)) throw new NotFoundException("Group message", id);
        return await repository.ListRecipientsAsync(id, cancellationToken);
    }

    public async Task<GroupMessageResponse> SendAsync(GroupMessageInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var message = DomainValidation.Run(
            () => GroupMessage.Create(ownership.ForNewRecord(), input.Text, input.ClientIds ?? [], timeProvider.GetUtcNow()), "text");
        var clients = await repository.ActiveClientsAsync(message.Recipients.Select(x => x.ClientId).ToArray(), cancellationToken);
        if (clients.Count != message.Recipients.Count)
            throw Validation("clientIds", "Some of these clients are not active any more. Reload the list and choose again.");
        if (clients.Any(x => GroupMessage.TextFor(message.Text, x.Name).Length > ChatMessage.MaximumTextLength))
            throw Validation("text", "The message is too long once the clients' names are filled in.");
        repository.Add(message);
        await repository.SaveChangesAsync(cancellationToken);
        signal.Wake();
        return new GroupMessageResponse(message.Id, message.Text, message.CreatedAt, message.Recipients.Count, 0, 0, 0);
    }

    private static ValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}
