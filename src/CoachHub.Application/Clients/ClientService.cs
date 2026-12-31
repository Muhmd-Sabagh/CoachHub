using System.Net.Mail;
using CoachHub.Application.Automations;
using CoachHub.Application.Coaches;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Media;
using CoachHub.Domain.Clients;

namespace CoachHub.Application.Clients;

public sealed class ClientService(
    IClientRepository repository,
    CoachOwnership ownership,
    ICoachRepository coaches,
    MediaService media,
    IClientAccounts accounts,
    ITransactionRunner transactions,
    IWorkspaceLimits limits,
    INewClientAutomations automations,
    TimeProvider timeProvider)
{
    public async Task<PagedResult<ClientResponse>> ListAsync(
        ClientQuery query,
        CancellationToken cancellationToken)
    {
        var today = Today();
        var page = await repository.ListAsync(query.Normalize(), today, cancellationToken);
        var attention = await repository.AttentionAsync(page.Items.Select(client => client.Id).ToArray(), today, cancellationToken);
        return new PagedResult<ClientResponse>(
            page.Items.Select(client => Map(client, today, attention.GetValueOrDefault(client.Id))).ToArray(),
            page.PageNumber,
            page.PageSize,
            page.TotalCount);
    }

    public async Task<ClientDetailResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var client = await FindRequiredAsync(id, cancellationToken);
        var today = Today();
        var payments = await repository.SubscriptionPaymentsAsync(client.Subscriptions.Select(x => x.Id).ToArray(), cancellationToken);
        return new ClientDetailResponse(
            await MapAsync(client, cancellationToken),
            client.Subscriptions
                .OrderByDescending(subscription => subscription.StartDate)
                .Select(subscription => SubscriptionService.Map(subscription, today, payments[subscription.Id]))
                .ToArray(),
            await accounts.GetAsync(client.Id, cancellationToken));
    }

    /// <summary>Creates a client (§3); with <see cref="ClientCreateInput.Invite"/>, also their login and invitation.</summary>
    public async Task<ClientResponse> CreateAsync(
        ClientCreateInput input,
        CancellationToken cancellationToken)
    {
        Validate(input.Name, input.Phone, input.Email);
        if (input.Invite && string.IsNullOrWhiteSpace(input.Email))
            throw Validation("email", "An email address is needed to invite the client.");
        var coachId = ownership.ForNewRecord();
        var client = Client.Create(
            coachId,
            input.Name,
            input.Phone,
            input.Email,
            input.JoinDate ?? Today());
        await limits.EnsureClientSlotAsync(coachId, cancellationToken);
        // Together, so a refused invitation (the email belongs to another account) does not leave a client behind.
        await transactions.RunAsync(async token =>
        {
            await repository.AddAsync(client, token);
            if (input.Invite) await accounts.InviteAsync(client, token);
            await automations.StartAsync(client, token);
        }, cancellationToken);
        return await MapAsync(client, cancellationToken);
    }

    public async Task<ClientResponse> UpdateAsync(
        Guid id,
        ClientUpdateInput input,
        CancellationToken cancellationToken)
    {
        Validate(input.Name, input.Phone, input.Email);
        var client = await FindRequiredAsync(id, cancellationToken);
        if (input.IsActive && !client.IsActive) await limits.EnsureClientSlotAsync(client.CoachId, cancellationToken);
        client.Update(
            input.Name,
            input.Phone,
            input.Email,
            input.IsActive);
        await transactions.RunAsync(async token =>
        {
            await repository.SaveChangesAsync(token);
            // Deactivating a client also disables their login and signs them out everywhere (§2). An email that another
            // account uses is refused for the client too, so the two never differ.
            await accounts.SyncAsync(client, token);
        }, cancellationToken);
        return await MapAsync(client, cancellationToken);
    }

    /// <summary>Creates the client's login if needed and (re)sends the set-password invitation.</summary>
    public async Task<ClientAccountResponse> InviteAsync(Guid id, CancellationToken cancellationToken)
    {
        var client = await FindRequiredAsync(id, cancellationToken);
        if (!client.IsActive) throw new ConflictException("Activate the client before inviting them.");
        if (string.IsNullOrWhiteSpace(client.Email))
            throw Validation("email", "Add the client's email address before inviting them.");
        return await accounts.InviteAsync(client, cancellationToken);
    }

    /// <summary>Sets the client's status by hand (§39); <c>null</c> input clears the override.</summary>
    public async Task<ClientResponse> SetStatusAsync(Guid id, ClientStatusInput? input, CancellationToken cancellationToken)
    {
        var client = await FindRequiredAsync(id, cancellationToken);
        if (input is null) client.ClearStatusOverride();
        else DomainValidation.Run(() => client.OverrideStatus(input.Status, input.Until, Today()), "status");
        await repository.SaveChangesAsync(cancellationToken);
        return await MapAsync(client, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var client = await FindRequiredAsync(id, cancellationToken);
        if (await repository.HasProtectedHistoryAsync(client, cancellationToken))
        {
            throw new ConflictException(
                "A client with invoices, renewals, delivered plans, or another coach's subscriptions cannot be deleted. Deactivate the client instead.");
        }
        var storageKeys = await repository.DeleteAsync(client, cancellationToken);
        await media.DeleteContentAsync(storageKeys, CancellationToken.None);
    }

    public async Task<ClientResponse> TransferAsync(
        Guid id,
        ClientTransferInput input,
        CancellationToken cancellationToken)
    {
        var client = await FindRequiredAsync(id, cancellationToken);
        var target = await coaches.FindAsync(input.CoachId, cancellationToken)
            ?? throw new NotFoundException("Coach", input.CoachId);
        if (!target.IsActive) throw new ConflictException("The selected coach is inactive.");
        if (target.Id == client.CoachId) throw new ConflictException("The client already belongs to this coach.");
        if (client.IsActive) await limits.EnsureClientSlotAsync(target.Id, cancellationToken);
        await repository.TransferAsync(client, target.Id, Today(), cancellationToken);
        var transferred = await FindRequiredAsync(id, cancellationToken);
        return await MapAsync(transferred, cancellationToken);
    }

    private async Task<ClientResponse> MapAsync(Client client, CancellationToken cancellationToken)
    {
        var today = Today();
        return Map(client, today, (await repository.AttentionAsync([client.Id], today, cancellationToken)).GetValueOrDefault(client.Id));
    }

    private static ClientResponse Map(Client client, DateOnly today, ClientAttention? attention) => new(
        client.Id,
        client.CoachId,
        client.Name,
        client.Phone,
        client.Email,
        client.JoinDate,
        client.GetSubscriptionStatus(today),
        client.IsActive,
        client.Subscriptions.Count,
        client.GetStatus(today),
        client.StatusOverride,
        client.StatusOverrideUntil,
        attention?.SubscriptionEndsOn,
        attention?.EndsSoon ?? false,
        attention?.LastActivityOn,
        attention?.IsQuiet);

    private async Task<Client> FindRequiredAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.FindAsync(id, cancellationToken)
        ?? throw new NotFoundException("Client", id);

    private DateOnly Today() => timeProvider.Today();

    private static ValidationException Validation(string field, string message) =>
        new(new Dictionary<string, string[]> { [field] = [message] });

    private static void Validate(string name, string? phone, string? email)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(name)) errors["name"] = ["A client name is required."];
        else if (name.Trim().Length > 255) errors["name"] = ["Name cannot exceed 255 characters."];
        if (!string.IsNullOrWhiteSpace(phone) && phone.Trim().Length > 50)
            errors["phone"] = ["Phone cannot exceed 50 characters."];
        if (!string.IsNullOrWhiteSpace(email) &&
            (!MailAddress.TryCreate(email.Trim(), out var address) ||
             !address.Address.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase)))
            errors["email"] = ["A valid email address is required."];
        if (errors.Count > 0) throw new ValidationException(errors);
    }
}
