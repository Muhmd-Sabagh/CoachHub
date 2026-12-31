using CoachHub.Domain.Clients;

namespace CoachHub.Application.Clients;

/// <param name="CoachEmail">The new coach's sign-in email: coaches never see a list of each other.</param>
public sealed record HandoverOfferInput(string CoachEmail, string? Message);

/// <summary>An open offer as the coach who made it sees it.</summary>
public sealed record HandoverResponse(
    Guid Id, Guid ClientId, string ClientName, string ToCoachName, string? Message, HandoverStatus Status,
    DateTimeOffset OfferedAt, DateTimeOffset ExpiresAt);

/// <summary>A client offered to the signed-in coach. Nothing else about the client until they move.</summary>
public sealed record IncomingHandoverResponse(
    Guid Id, string ClientName, string FromCoachName, string? Message, DateTimeOffset OfferedAt, DateTimeOffset ExpiresAt);

public sealed record HandoversResponse(IReadOnlyList<HandoverResponse> Offered, IReadOnlyList<IncomingHandoverResponse> Incoming);

/// <summary>An offer waiting for the signed-in client's answer, or for the new coach's after they agreed.</summary>
public sealed record MyHandoverResponse(
    Guid Id, string FromCoachName, string ToCoachName, string? Message, HandoverStatus Status, DateTimeOffset ExpiresAt);

/// <summary>A coach who can receive a client.</summary>
public sealed record HandoverTarget(Guid CoachId, string DisplayName);

public interface IHandoverRepository
{
    /// <summary>The active coach who signs in with this email. Accounts are not tenant data.</summary>
    Task<HandoverTarget?> FindCoachByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>The visible offers that are not closed; some may have lapsed (tracked).</summary>
    Task<IReadOnlyList<ClientHandover>> ListUnclosedAsync(Guid? clientId, CancellationToken cancellationToken);

    /// <summary>System work only: the offers this coach may answer.</summary>
    Task<IReadOnlyList<ClientHandover>> ListForReceiverAsync(Guid toCoachId, CancellationToken cancellationToken);
    Task<ClientHandover?> FindAsync(Guid id, CancellationToken cancellationToken);
    void Add(ClientHandover handover);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
