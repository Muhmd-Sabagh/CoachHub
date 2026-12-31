using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Clients;

[JsonConverter(typeof(JsonStringEnumConverter<HandoverStatus>))]
public enum HandoverStatus
{
    /// <summary>Offered; the client has not answered. The new coach knows nothing yet.</summary>
    AwaitingClient,
    /// <summary>The client agreed; the new coach has not answered.</summary>
    AwaitingCoach,
    /// <summary>Everybody agreed and the client moved.</summary>
    Completed,
    DeclinedByClient,
    DeclinedByCoach,
    Cancelled,
    /// <summary>Nobody answered in time.</summary>
    Expired
}

/// <summary>
/// A coach's offer to hand a client over to another coach (P29, D7). The client answers first, so the new coach hears
/// about them only with their consent; when the new coach accepts too, the client moves. It belongs to the coach who
/// offers it and keeps the names as they were, because afterwards neither coach sees the other's records.
/// </summary>
public sealed class ClientHandover : Entity, ITenantOwned
{
    /// <summary>How long an offer waits for its answers.</summary>
    public const int ValidDays = 14;
    public const int MaximumMessageLength = 500;

    private ClientHandover() { }

    /// <summary>The coach who offers the client.</summary>
    public Guid CoachId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid ToCoachId { get; private set; }
    public string FromCoachName { get; private set; } = string.Empty;
    public string ToCoachName { get; private set; } = string.Empty;
    public string ClientName { get; private set; } = string.Empty;

    /// <summary>A note the client and the new coach both read.</summary>
    public string? Message { get; private set; }

    /// <summary>As last changed; read <see cref="StatusOn"/>, which also knows when the offer lapsed.</summary>
    public HandoverStatus Status { get; private set; }
    public DateTimeOffset OfferedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? ClientAnsweredAt { get; private set; }

    /// <summary>When the offer was completed, declined, cancelled or replaced.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    public static ClientHandover Offer(
        Client client, string fromCoachName, Guid toCoachId, string toCoachName, string? message, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(fromCoachName);
        ArgumentException.ThrowIfNullOrWhiteSpace(toCoachName);
        if (TenantKey.Required(toCoachId) == client.CoachId)
            throw new ArgumentException("Choose another coach.", nameof(toCoachId));
        var note = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
        if (note?.Length > MaximumMessageLength)
            throw new ArgumentException($"The message can have at most {MaximumMessageLength} characters.", nameof(message));
        return new ClientHandover
        {
            CoachId = client.CoachId, ClientId = client.Id, ClientName = client.Name, FromCoachName = fromCoachName,
            ToCoachId = toCoachId, ToCoachName = toCoachName, Message = note,
            Status = HandoverStatus.AwaitingClient, OfferedAt = now, ExpiresAt = now.AddDays(ValidDays)
        };
    }

    public HandoverStatus StatusOn(DateTimeOffset now) => ClosedAt is null && now >= ExpiresAt ? HandoverStatus.Expired : Status;

    public bool IsOpen(DateTimeOffset now) => StatusOn(now) is HandoverStatus.AwaitingClient or HandoverStatus.AwaitingCoach;

    public void AnswerAsClient(bool accept, DateTimeOffset now)
    {
        Require(HandoverStatus.AwaitingClient, now);
        ClientAnsweredAt = now;
        if (accept) Status = HandoverStatus.AwaitingCoach;
        else Close(HandoverStatus.DeclinedByClient, now);
    }

    public void AnswerAsCoach(bool accept, DateTimeOffset now)
    {
        Require(HandoverStatus.AwaitingCoach, now);
        Close(accept ? HandoverStatus.Completed : HandoverStatus.DeclinedByCoach, now);
    }

    public void Cancel(DateTimeOffset now)
    {
        if (!IsOpen(now)) throw NotOpen();
        Close(HandoverStatus.Cancelled, now);
    }

    /// <summary>Records that a lapsed offer is over, so a new one can be made.</summary>
    public void CloseExpired(DateTimeOffset now)
    {
        if (StatusOn(now) == HandoverStatus.Expired && ClosedAt is null) Close(HandoverStatus.Expired, now);
    }

    private void Require(HandoverStatus status, DateTimeOffset now)
    {
        if (StatusOn(now) != status) throw NotOpen();
    }

    private void Close(HandoverStatus status, DateTimeOffset now) => (Status, ClosedAt) = (status, now);

    private static InvalidOperationException NotOpen() => new("This handover is no longer open.");
}
