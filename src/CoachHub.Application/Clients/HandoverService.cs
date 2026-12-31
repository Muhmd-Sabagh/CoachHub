using CoachHub.Application.Coaches;
using CoachHub.Application.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.Notifications;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Communications;

namespace CoachHub.Application.Clients;

/// <summary>
/// Hands a client over to another coach (P29, D7): the coach offers, the client agrees, the new coach accepts. The
/// caller's own part runs inside their tenant; the new coach's part is <see cref="HandoverReceiver"/>.
/// </summary>
public sealed class HandoverService(
    IHandoverRepository repository,
    IClientRepository clients,
    IClientAccounts accounts,
    ICoachRepository coaches,
    CoachOwnership ownership,
    NotificationCenter notifications,
    ISystemWork systemWork,
    TimeProvider timeProvider)
{
    public async Task<HandoversResponse> ListAsync(CancellationToken cancellationToken)
    {
        var coachId = ownership.ForNewRecord();
        var now = timeProvider.GetUtcNow();
        var offered = await repository.ListUnclosedAsync(null, cancellationToken);
        return new HandoversResponse(
            offered.Where(x => x.IsOpen(now)).Select(x => Map(x, now)).ToArray(),
            await systemWork.RunAsync<HandoverReceiver, IReadOnlyList<IncomingHandoverResponse>>(x => x.ListAsync(coachId, cancellationToken)));
    }

    public async Task<HandoverResponse> OfferAsync(Guid clientId, HandoverOfferInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var client = await clients.FindAsync(clientId, cancellationToken) ?? throw new NotFoundException("Client", clientId);
        if (!client.IsActive) throw new ConflictException("Activate the client before handing them over.");
        if ((await accounts.GetAsync(client.Id, cancellationToken)).State != ClientAccountState.Active)
            throw new ConflictException("The client must sign in once first, because they have to agree to the handover.");
        if (string.IsNullOrWhiteSpace(input.CoachEmail)) throw Invalid("coachEmail", "Enter the new coach's email address.");
        var target = await repository.FindCoachByEmailAsync(input.CoachEmail.Trim(), cancellationToken)
            ?? throw Invalid("coachEmail", "No active coach signs in with this email address.");
        if (target.CoachId == client.CoachId) throw Invalid("coachEmail", "This is your own address. Enter another coach's.");

        var now = timeProvider.GetUtcNow();
        foreach (var earlier in await repository.ListUnclosedAsync(client.Id, cancellationToken))
        {
            if (earlier.IsOpen(now)) throw new ConflictException("The client is already being handed over. Cancel that offer first.");
            earlier.CloseExpired(now);
        }
        // On its own: the database allows one unclosed offer per client.
        await repository.SaveChangesAsync(cancellationToken);
        var coach = await coaches.FindAsync(client.CoachId, cancellationToken) ?? throw new NotFoundException("Coach", client.CoachId);
        ClientHandover? handover = null;
        DomainValidation.Run(() => handover = ClientHandover.Offer(
            client, coach.DisplayName, target.CoachId, target.DisplayName, input.Message, now), "message");
        repository.Add(handover!);
        await repository.SaveChangesAsync(cancellationToken);
        await notifications.NotifyClientAsync(HandoverNotices.For(handover!, client.CoachId, client.Id, "offered", "/app"), cancellationToken);
        return Map(handover!, now);
    }

    /// <summary>The coach takes the offer back.</summary>
    public async Task CancelAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var handover = (await repository.ListUnclosedAsync(clientId, cancellationToken)).FirstOrDefault(x => x.IsOpen(now))
            ?? throw new NotFoundException("Handover", clientId);
        handover.Cancel(now);
        await repository.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The client's open offer, if any.</summary>
    public async Task<IReadOnlyList<MyHandoverResponse>> MineAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return (await repository.ListUnclosedAsync(clientId, cancellationToken)).Where(x => x.IsOpen(now))
            .Select(x => new MyHandoverResponse(x.Id, x.FromCoachName, x.ToCoachName, x.Message, x.Status, x.ExpiresAt)).ToArray();
    }

    public async Task AnswerAsClientAsync(Guid clientId, Guid id, bool accept, CancellationToken cancellationToken)
    {
        var handover = await repository.FindAsync(id, cancellationToken);
        if (handover is null || handover.ClientId != clientId) throw new NotFoundException("Handover", id);
        HandoverReceiver.Answer(() => handover.AnswerAsClient(accept, timeProvider.GetUtcNow()));
        await repository.SaveChangesAsync(cancellationToken);
        if (accept) await systemWork.RunAsync<HandoverReceiver, bool>(x => x.AnnounceAsync(id, cancellationToken));
        else await notifications.NotifyCoachAsync(
            HandoverNotices.For(handover, handover.CoachId, clientId, "clientDeclined", $"/clients/{clientId}"), cancellationToken);
    }

    /// <summary>The new coach's answer; accepting moves the client into their workspace and returns the client's ID.</summary>
    public Task<Guid> AnswerAsCoachAsync(Guid id, bool accept, CancellationToken cancellationToken)
    {
        var coachId = ownership.ForNewRecord();
        return systemWork.RunAsync<HandoverReceiver, Guid>(x => x.AnswerAsync(id, coachId, accept, cancellationToken));
    }

    private static HandoverResponse Map(ClientHandover x, DateTimeOffset now) =>
        new(x.Id, x.ClientId, x.ClientName, x.ToCoachName, x.Message, x.StatusOn(now), x.OfferedAt, x.ExpiresAt);

    private static ValidationException Invalid(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>
/// The receiving coach's side of a handover. It runs as system work (<see cref="ISystemWork"/>), because the client
/// still belongs to the other coach; every method therefore checks that the offer was made to the coach it is given and
/// that the client agreed.
/// </summary>
public sealed class HandoverReceiver(
    IHandoverRepository repository,
    IClientRepository clients,
    ClientService clientService,
    ITransactionRunner transactions,
    NotificationCenter notifications,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<IncomingHandoverResponse>> ListAsync(Guid toCoachId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return (await repository.ListForReceiverAsync(toCoachId, cancellationToken))
            .Where(x => x.StatusOn(now) == HandoverStatus.AwaitingCoach)
            .Select(x => new IncomingHandoverResponse(x.Id, x.ClientName, x.FromCoachName, x.Message, x.OfferedAt, x.ExpiresAt)).ToArray();
    }

    /// <summary>Tells the new coach that the client agreed.</summary>
    public async Task<bool> AnnounceAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await repository.FindAsync(id, cancellationToken) is not { Status: HandoverStatus.AwaitingCoach } handover) return false;
        await notifications.NotifyCoachAsync(HandoverNotices.For(handover, handover.ToCoachId, null, "received", "/clients"), cancellationToken);
        return true;
    }

    public async Task<Guid> AnswerAsync(Guid id, Guid toCoachId, bool accept, CancellationToken cancellationToken)
    {
        var handover = await repository.FindAsync(id, cancellationToken);
        if (handover is null || handover.ToCoachId != toCoachId || handover.ClientAnsweredAt is null)
            throw new NotFoundException("Handover", id);
        var (fromCoachId, clientId) = (handover.CoachId, handover.ClientId);
        await transactions.RunAsync(async token =>
        {
            Answer(() => handover.AnswerAsCoach(accept, timeProvider.GetUtcNow()));
            // Saved first: its row version decides between this answer and the other coach's cancelling.
            await repository.SaveChangesAsync(token);
            if (!accept) return;
            var client = await clients.FindAsync(clientId, token);
            if (client is not { IsActive: true } || client.CoachId != fromCoachId) throw new ConflictException("This handover is no longer open.");
            await clientService.TransferAsync(clientId, new ClientTransferInput(toCoachId), token);
        }, cancellationToken);
        await notifications.NotifyClientAsync(HandoverNotices.For(
            handover, accept ? toCoachId : fromCoachId, clientId, accept ? "completedClient" : "coachDeclinedClient", "/app"), cancellationToken);
        await notifications.NotifyCoachAsync(HandoverNotices.For(
            handover, fromCoachId, null, accept ? "completed" : "coachDeclined", "/clients"), cancellationToken);
        return clientId;
    }

    /// <summary>An offer answered twice, lapsed or cancelled is a conflict, not an error.</summary>
    internal static void Answer(Action answer)
    {
        try { answer(); }
        catch (InvalidOperationException) { throw new ConflictException("This handover is no longer open."); }
    }
}

internal static class HandoverNotices
{
    /// <summary>{0} the client, {1} the coach who offers, {2} the new coach.</summary>
    public static EventNotice For(ClientHandover x, Guid coachId, Guid? clientId, string step, string link) => new(
        NotificationEvent.ClientHandover, coachId, clientId,
        NoticeText.Of($"notice.handover.{step}.title", x.ClientName, x.FromCoachName, x.ToCoachName),
        NoticeText.Of($"notice.handover.{step}.body", x.ClientName, x.FromCoachName, x.ToCoachName),
        link, $"handover:{x.Id}:{step}");
}
