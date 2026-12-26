using System.Text.Json.Serialization;
using CoachHub.Application.Common.Models;
using CoachHub.Domain.Clients;

namespace CoachHub.Application.Clients;

/// <param name="CoachId">Required when an administrator creates the client; ignored for coaches.</param>
/// <param name="Invite">Creates the client's login and emails a set-password invitation; needs an email.</param>
public sealed record ClientCreateInput(
    string Name,
    string? Phone,
    string? Email,
    DateOnly? JoinDate,
    Guid? CoachId = null,
    bool Invite = false);

/// <summary>A manual status (§39), until the end of <paramref name="Until"/> or until cleared.</summary>
public sealed record ClientStatusInput(ClientStatus Status, DateOnly? Until);

/// <summary>The client's login: none yet, invited (no password set), active, or disabled.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClientAccountState>))]
public enum ClientAccountState
{
    None,
    Invited,
    Active,
    Disabled
}

public sealed record ClientAccountResponse(ClientAccountState State, string? Email, DateTimeOffset? LastLoginAt);

public sealed record ClientTransferInput(Guid CoachId);

public sealed record ClientUpdateInput(
    string Name,
    string? Phone,
    string? Email,
    bool IsActive);

/// <param name="SubscriptionEndsOn">The latest end date of the client's subscriptions with their coach.</param>
/// <param name="LastActivityOn">The last day the client recorded something (P24); null for the client themselves.</param>
/// <param name="IsQuiet">Recorded nothing for the coach's quiet days (P24); null for the client themselves.</param>
public sealed record ClientResponse(
    Guid Id,
    Guid CoachId,
    string Name,
    string? Phone,
    string? Email,
    DateOnly JoinDate,
    SubscriptionStatus SubscriptionStatus,
    bool IsActive,
    int SubscriptionCount,
    ClientStatus Status,
    ClientStatus? StatusOverride,
    DateOnly? StatusOverrideUntil,
    DateOnly? SubscriptionEndsOn = null,
    bool EndsSoon = false,
    DateOnly? LastActivityOn = null,
    bool? IsQuiet = null);

/// <summary>What the coach should notice about a client (P24).</summary>
public sealed record ClientAttention(DateOnly? SubscriptionEndsOn, bool EndsSoon, DateOnly? LastActivityOn, bool IsQuiet);

public sealed record ClientDetailResponse(
    ClientResponse Client,
    IReadOnlyList<SubscriptionResponse> Subscriptions,
    ClientAccountResponse Account);

/// <summary>
/// The client's login account (onboarding, §2). Creating it never sets a password: the client
/// chooses one from the emailed invitation.
/// </summary>
public interface IClientAccounts
{
    Task<ClientAccountResponse> GetAsync(Guid clientId, CancellationToken cancellationToken);

    /// <summary>Creates the login when missing and emails a set-password invitation (again).</summary>
    Task<ClientAccountResponse> InviteAsync(Client client, CancellationToken cancellationToken);

    /// <summary>Keeps the login in step with the client: name, email, and active state (ending sessions when deactivated).</summary>
    Task SyncAsync(Client client, CancellationToken cancellationToken);
}

public sealed record ClientQuery
{
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 20;
    public string? SearchTerm { get; init; }
    public SubscriptionStatus? SubscriptionStatus { get; init; }
    public ClientStatus? Status { get; init; }
    public bool? IsActive { get; init; }
    /// <summary>True lists only clients whose subscription ends soon (P24).</summary>
    public bool? EndsSoon { get; init; }
    /// <summary>True lists only clients who went quiet (P24).</summary>
    public bool? Quiet { get; init; }
    public DateOnly? JoinDateFrom { get; init; }
    public DateOnly? JoinDateTo { get; init; }
    public string? SortBy { get; init; }
    public bool SortDescending { get; init; }

    public ClientQuery Normalize() => this with
    {
        PageNumber = Math.Clamp(PageNumber, 1, PagedRequest.MaximumPageNumber),
        PageSize = Math.Clamp(PageSize, 1, 100),
        SearchTerm = string.IsNullOrWhiteSpace(SearchTerm) ? null : SearchTerm.Trim(),
        SortBy = string.IsNullOrWhiteSpace(SortBy) ? null : SortBy.Trim().ToLowerInvariant()
    };
}

public sealed record SubscriptionInput(
    Guid PackageId,
    DateOnly StartDate,
    int DurationMonths,
    decimal Price,
    Guid CurrencyId,
    Guid? PaymentAccountId,
    int RenewalCount);

public sealed record SubscriptionRenewalInput(
    int DurationMonths,
    decimal Price,
    Guid CurrencyId,
    Guid? PaymentAccountId);

public sealed record SubscriptionRenewalResponse(
    Guid Id,
    int SequenceNumber,
    DateOnly PreviousEndDate,
    DateOnly NewEndDate,
    int DurationMonths,
    decimal Price,
    Guid CurrencyId,
    Guid? PaymentAccountId,
    DateTimeOffset RecordedAt);

/// <param name="UnbilledPeriods">The periods nobody invoiced yet: 0 for the original sale, else the renewal's sequence number.</param>
/// <param name="RefundedPeriods">The periods whose invoice was refunded in full; they may be billed again.</param>
public sealed record SubscriptionResponse(
    Guid Id,
    Guid ClientId,
    Guid PackageId,
    DateOnly StartDate,
    DateOnly EndDate,
    int DurationMonths,
    decimal Price,
    Guid CurrencyId,
    Guid? PaymentAccountId,
    int RenewalCount,
    bool IsActive,
    IReadOnlyList<SubscriptionRenewalResponse> Renewals,
    SubscriptionStatus Status = SubscriptionStatus.Active,
    SubscriptionPaymentStatus PaymentStatus = SubscriptionPaymentStatus.NoInvoice,
    DateTimeOffset? SuspendedAt = null,
    string? SuspensionReason = null,
    DateOnly? ResumesOn = null,
    bool SuspendedForOverdueInvoice = false,
    IReadOnlyList<int>? UnbilledPeriods = null,
    IReadOnlyList<int>? RefundedPeriods = null);

/// <summary>Why the coach pauses the subscription (§57 Suspended), and optionally the day it runs again (P22).</summary>
public sealed record SubscriptionSuspendInput(string Reason, DateOnly? ResumesOn = null);