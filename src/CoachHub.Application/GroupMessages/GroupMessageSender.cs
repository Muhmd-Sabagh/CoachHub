using CoachHub.Application.Chat;
using CoachHub.Application.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.Notifications;
using CoachHub.Domain.Chat;
using CoachHub.Domain.GroupMessages;
using Microsoft.Extensions.Logging;

namespace CoachHub.Application.GroupMessages;

/// <summary>
/// The background pass for group messages (P33). Each client's message is sent on its own as the coach
/// (<see cref="ISystemWork.RunAsCoachAsync"/>), so one that fails doesn't hold up the others.
/// </summary>
public sealed class GroupMessageSender(
    IGroupMessageRepository repository, IRecipientDirectory directory, ISystemWork systemWork, ILogger<GroupMessageSender> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var accounts = new Dictionary<Guid, Guid?>();
        foreach (var waiting in await repository.ListWaitingAsync(cancellationToken))
        {
            if (!accounts.TryGetValue(waiting.CoachId, out var userId))
                accounts[waiting.CoachId] = userId = (await directory.CoachAsync(waiting.CoachId, cancellationToken)).FirstOrDefault()?.UserId;
            if (userId is not { } coachUser) continue;
            Task<bool> Work(Func<GroupMessageWork, Task<bool>> work) => systemWork.RunAsCoachAsync(waiting.CoachId, coachUser, work);
            try
            {
                await Work(x => x.SendAsync(waiting.RecipientId, cancellationToken));
            }
            catch (ConflictException)
            {
                // The chat changed at that moment; the next pass tries again.
                logger.LogInformation("Group message {Recipient} waits for the next pass.", waiting.RecipientId);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Group message {Recipient} failed.", waiting.RecipientId);
                await GiveUpAsync(() => Work(x => x.GiveUpAsync(waiting.RecipientId, cancellationToken)), waiting);
            }
        }
    }

    private async Task GiveUpAsync(Func<Task> giveUp, WaitingGroupMessage waiting)
    {
        try { await giveUp(); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Group message {Recipient} could not be marked as not sent.", waiting.RecipientId);
        }
    }
}

/// <summary>A group message for one client, in its own scope as their coach.</summary>
public sealed class GroupMessageWork(
    IGroupMessageRepository repository, ChatService chat, ITransactionRunner transactions, TimeProvider timeProvider)
{
    /// <summary>False when it was not sent: the client was deactivated or handed over, or it waited too long.</summary>
    public async Task<bool> SendAsync(Guid recipientId, CancellationToken cancellationToken)
    {
        if (await repository.FindRecipientAsync(recipientId, cancellationToken) is not var (recipient, text, createdAt) ||
            recipient.Status != GroupMessageStatus.Pending) return false;
        var client = (await repository.ActiveClientsAsync([recipient.ClientId], cancellationToken)).SingleOrDefault();
        if (client is null || createdAt < timeProvider.GetUtcNow().AddHours(-GroupMessage.LateHours))
        {
            recipient.MarkNotSent();
            await repository.SaveChangesAsync(cancellationToken);
            return false;
        }
        await transactions.RunAsync(async token =>
        {
            // Marked first: its row version lets only one process send it, and a failure takes the mark back.
            recipient.MarkSent();
            await repository.SaveChangesAsync(token);
            var sent = await chat.SendAsync(client.Id, new ChatSendInput(GroupMessage.TextFor(text, client.Name)), ChatParticipant.Coach, token);
            recipient.LinkTo(sent.Id);
            await repository.SaveChangesAsync(token);
        }, cancellationToken);
        return true;
    }

    public async Task<bool> GiveUpAsync(Guid recipientId, CancellationToken cancellationToken)
    {
        if (await repository.FindRecipientAsync(recipientId, cancellationToken) is not var (recipient, _, _) ||
            recipient.Status != GroupMessageStatus.Pending) return false;
        recipient.MarkNotSent();
        await repository.SaveChangesAsync(cancellationToken);
        return true;
    }
}
