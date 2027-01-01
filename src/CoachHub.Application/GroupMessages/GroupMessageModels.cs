using CoachHub.Application.Common.Models;
using CoachHub.Domain.GroupMessages;

namespace CoachHub.Application.GroupMessages;

public sealed record GroupMessageInput(string Text, IReadOnlyList<Guid> ClientIds);

/// <param name="ClientCount">Everyone it was written for who is still the coach's client.</param>
/// <param name="ReadCount">Clients who read it in their chat.</param>
public sealed record GroupMessageResponse(
    Guid Id, string Text, DateTimeOffset CreatedAt, int ClientCount, int SentCount, int NotSentCount, int ReadCount);

public sealed record GroupMessageRecipientResponse(Guid ClientId, string Name, GroupMessageStatus Status, DateTimeOffset? ReadAt);

public sealed record GroupMessageClient(Guid Id, string Name);

/// <summary>A client who waits for a group message, and whose coach sends it.</summary>
public sealed record WaitingGroupMessage(Guid RecipientId, Guid CoachId);

/// <summary>Tells the background worker that a group message is waiting, so it goes out at once.</summary>
public interface IGroupMessageSignal
{
    void Wake();
}

public interface IGroupMessageRepository
{
    Task<PagedResult<GroupMessageResponse>> ListAsync(PagedRequest request, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<GroupMessageRecipientResponse>> ListRecipientsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The coach's active clients among the IDs.</summary>
    Task<IReadOnlyList<GroupMessageClient>> ActiveClientsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>System work: every client who still waits for a group message, the oldest first.</summary>
    Task<IReadOnlyList<WaitingGroupMessage>> ListWaitingAsync(CancellationToken cancellationToken);

    /// <summary>A visible recipient (tracked) with the message it is part of.</summary>
    Task<(GroupMessageRecipient Recipient, string Text, DateTimeOffset CreatedAt)?> FindRecipientAsync(Guid id, CancellationToken cancellationToken);

    void Add(GroupMessage message);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
