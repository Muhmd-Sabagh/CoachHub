using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.GroupMessages;

[JsonConverter(typeof(JsonStringEnumConverter<GroupMessageStatus>))]
public enum GroupMessageStatus
{
    Pending,
    Sent,
    NotSent
}

/// <summary>
/// One message a coach writes for many clients (§66, P33). Each client gets it as an ordinary chat message of their
/// own and never learns who else did; this row is the coach's record of it.
/// </summary>
public sealed class GroupMessage : Entity, ITenantOwned
{
    public const int MaximumTextLength = 2000;
    public const int MaximumRecipients = 500;

    /// <summary>A message that couldn't go out for this long is out of date and is not sent any more.</summary>
    public const int LateHours = 24;

    /// <summary>Stands for the client's name, as in automatic messages (P31).</summary>
    public const string NamePlaceholder = "{name}";

    private readonly List<GroupMessageRecipient> _recipients = [];

    private GroupMessage() { }

    public Guid CoachId { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public IReadOnlyCollection<GroupMessageRecipient> Recipients => _recipients;

    public static GroupMessage Create(Guid coachId, string? text, IReadOnlyCollection<Guid> clientIds, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(clientIds);
        var body = text?.Trim();
        if (string.IsNullOrEmpty(body)) throw new ArgumentException("Write a message.", nameof(text));
        if (body.Length > MaximumTextLength)
            throw new ArgumentException($"A message to many clients has at most {MaximumTextLength} characters.", nameof(text));
        var clients = clientIds.Distinct().ToArray();
        if (clients.Length == 0) throw new ArgumentException("Choose at least one client.", nameof(clientIds));
        if (clients.Length > MaximumRecipients)
            throw new ArgumentException($"Send to at most {MaximumRecipients} clients at once.", nameof(clientIds));
        var message = new GroupMessage { CoachId = TenantKey.Required(coachId), Text = body, CreatedAt = now };
        message._recipients.AddRange(clients.Select(client => new GroupMessageRecipient(message.CoachId, message.Id, client)));
        return message;
    }

    /// <summary>The text one client gets.</summary>
    public static string TextFor(string text, string clientName) =>
        text.Replace(NamePlaceholder, clientName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>One client a group message goes to, and the chat message it became.</summary>
public sealed class GroupMessageRecipient : Entity, ITenantOwned
{
    private GroupMessageRecipient() { }

    internal GroupMessageRecipient(Guid coachId, Guid groupMessageId, Guid clientId)
    {
        if (clientId == Guid.Empty) throw new ArgumentException("A client is required.", nameof(clientId));
        CoachId = coachId;
        GroupMessageId = groupMessageId;
        ClientId = clientId;
    }

    public Guid CoachId { get; private set; }
    public Guid GroupMessageId { get; private set; }
    public Guid ClientId { get; private set; }
    // Delivery bookkeeping: the chat message itself is in the trail.
    [AuditIgnore] public GroupMessageStatus Status { get; private set; } = GroupMessageStatus.Pending;
    /// <summary>The client's own chat message, referenced by ID only; its read time is the client's.</summary>
    [AuditIgnore] public Guid? ChatMessageId { get; private set; }

    public void MarkSent() => Close(GroupMessageStatus.Sent);

    public void MarkNotSent() => Close(GroupMessageStatus.NotSent);

    public void LinkTo(Guid chatMessageId)
    {
        if (Status != GroupMessageStatus.Sent) throw new InvalidOperationException("Only a sent message has a chat message.");
        ChatMessageId = chatMessageId;
    }

    private void Close(GroupMessageStatus status)
    {
        if (Status != GroupMessageStatus.Pending) throw new InvalidOperationException("The message was handled already.");
        Status = status;
    }
}
