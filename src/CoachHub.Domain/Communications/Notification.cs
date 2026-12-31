using System.Text.Json.Serialization;
using CoachHub.Domain.Common;

namespace CoachHub.Domain.Communications;

/// <summary>How a notification reaches its recipient. <see cref="InApp"/> is the in-app list (P14), delivered live.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NotificationChannel>))]
public enum NotificationChannel { Email, WhatsApp, InApp }
[JsonConverter(typeof(JsonStringEnumConverter<NotificationStatus>))]
public enum NotificationStatus { Pending, Processing, Sent, Failed, Cancelled }

/// <summary>The events that notify a user (§42).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NotificationEvent>))]
public enum NotificationEvent
{
    NewWorkout,
    NewDiet,
    NewProgram,
    ProgramUpdated,
    CheckInRequired,
    CheckInReviewed,
    NewMessage,
    SubscriptionExpired,
    SubscriptionEndingSoon,
    /// <summary>The coach's own platform plan ends within a week (P26).</summary>
    PlatformPlanEnding,
    /// <summary>The coach's own platform plan ended: it is due, or the workspace became read-only (P26).</summary>
    PlatformPlanEnded,
    /// <summary>A client is offered to another coach, or an offer was answered (P29).</summary>
    ClientHandover,
    /// <summary>The coach's automatic steps ask the client to fill in a form (P31).</summary>
    FormRequested,
    /// <summary>One of the coach's automatic steps could not run (P31).</summary>
    AutomationProblem
}

public sealed class Notification : Entity, IOptionalTenantOwned
{
    public const int MaximumLinkLength = 300;
    public const int MaximumEventKeyLength = 200;

    /// <summary>
    /// The waits after each failed attempt. Together they span almost 14 hours, so a message outlives an overnight
    /// provider outage while a password reset link (valid for a day) still works when it arrives.
    /// </summary>
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromHours(6)
    ];

    /// <summary>How long an attempt may stay unfinished before it counts as interrupted. Longer than any send may take.</summary>
    public static readonly TimeSpan AttemptLease = TimeSpan.FromMinutes(5);

    public static int MaximumAttempts => RetryDelays.Length + 1;

    private Notification() { }
    /// <summary>The coach that scheduled the message, or null for platform messages such as password resets.</summary>
    public Guid? CoachId { get; private set; }
    public Guid? ClientId { get; private set; }

    /// <summary>
    /// Account security mail (invitations, password resets): always sent, whatever the platform's
    /// notification switches say.
    /// </summary>
    public bool IsAccountMessage { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public string Recipient { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    // May carry one-time links (password reset); never audited.
    [AuditIgnore] public string Body { get; private set; } = string.Empty;
    public DateTimeOffset ScheduledAt { get; private set; }
    public NotificationStatus Status { get; private set; }
    public int AttemptCount { get; private set; }
    /// <summary>
    /// When a started message may be tried again: after a failure, the next retry; while processing, the end of the
    /// attempt's lease, so a restart cannot strand it. Null before the first attempt and once nothing more will be tried.
    /// </summary>
    [AuditIgnore] public DateTimeOffset? NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public string? LastError { get; private set; }

    /// <summary>The account an event notification is for (P14); null for manual and account mail.</summary>
    public Guid? RecipientUserId { get; private set; }
    public NotificationEvent? Event { get; private set; }
    /// <summary>Where the in-app notification leads, as an app path such as <c>/app/chat</c>.</summary>
    public string? Link { get; private set; }
    /// <summary>
    /// Identifies the occurrence, so time-based events (a check-in due date, an expired subscription) notify once
    /// per recipient.
    /// </summary>
    public string? EventKey { get; private set; }
    [AuditIgnore] public DateTimeOffset? ReadAt { get; private set; }

    public static Notification Schedule(Guid? coachId, Guid? clientId, NotificationChannel channel, string recipient,
        string subject, string body, DateTimeOffset scheduledAt, bool isAccountMessage)
    {
        if (channel == NotificationChannel.InApp) throw new ArgumentException("In-app notifications are created for an event.", nameof(channel));
        recipient = Required(recipient, 320, nameof(recipient));
        subject = Required(subject, 200, nameof(subject));
        body = Required(body, 10_000, nameof(body));
        return new() { CoachId = TenantKey.Optional(coachId), ClientId = clientId, Channel = channel, Recipient = recipient,
            Subject = subject, Body = body, ScheduledAt = scheduledAt, Status = NotificationStatus.Pending,
            IsAccountMessage = isAccountMessage };
    }

    /// <summary>An event notification for one account (§42): in-app (shown at once) or a copy through the outbox.</summary>
    public static Notification ForEvent(Guid coachId, Guid? clientId, Guid recipientUserId, NotificationChannel channel,
        string recipient, NotificationEvent @event, string title, string body, string? link, string? eventKey, DateTimeOffset now)
    {
        if (recipientUserId == Guid.Empty) throw new ArgumentException("A recipient is required.", nameof(recipientUserId));
        if (!Enum.IsDefined(@event)) throw new ArgumentException("Unknown event.", nameof(@event));
        if (channel is not (NotificationChannel.InApp or NotificationChannel.Email))
            throw new ArgumentException("Event notifications are in-app or email.", nameof(channel));
        var path = Optional(link, MaximumLinkLength, nameof(link));
        if (path is not null && !path.StartsWith('/')) throw new ArgumentException("A link is an app path.", nameof(link));
        var notification = new Notification
        {
            CoachId = TenantKey.Required(coachId),
            ClientId = clientId,
            Channel = channel,
            Recipient = Required(recipient, 320, nameof(recipient)),
            Subject = Required(title, 200, nameof(title)),
            Body = Required(body, 10_000, nameof(body)),
            ScheduledAt = now,
            Status = channel == NotificationChannel.InApp ? NotificationStatus.Sent : NotificationStatus.Pending,
            SentAt = channel == NotificationChannel.InApp ? now : null,
            RecipientUserId = recipientUserId,
            Event = @event,
            Link = path,
            EventKey = Optional(eventKey, MaximumEventKeyLength, nameof(eventKey))
        };
        return notification;
    }

    /// <summary>The recipient opened the in-app notification; reading twice keeps the first time.</summary>
    public void MarkRead(DateTimeOffset at)
    {
        if (Channel != NotificationChannel.InApp) throw new InvalidOperationException("Only in-app notifications are read.");
        ReadAt ??= at;
    }

    /// <summary>Begins an attempt, or takes over one that was interrupted.</summary>
    public void Start(DateTimeOffset now)
    {
        if (Status is not (NotificationStatus.Pending or NotificationStatus.Failed or NotificationStatus.Processing) || AttemptsExhausted)
            throw new InvalidOperationException();
        Status = NotificationStatus.Processing;
        AttemptCount++;
        NextAttemptAt = now + AttemptLease;
    }

    public bool AttemptsExhausted => AttemptCount >= MaximumAttempts;

    public void MarkSent(DateTimeOffset at) { Status = NotificationStatus.Sent; SentAt = at; LastError = null; NextAttemptAt = null; }

    /// <summary>Records a failed attempt and plans the next one, if any is left.</summary>
    public void MarkFailed(string error, DateTimeOffset now)
    {
        Status = NotificationStatus.Failed;
        LastError = error.Length > 1000 ? error[..1000] : error;
        NextAttemptAt = AttemptsExhausted ? null : now + RetryDelays[Math.Max(AttemptCount - 1, 0)];
    }

    public void Cancel() { if (Status == NotificationStatus.Sent) throw new InvalidOperationException(); Status = NotificationStatus.Cancelled; NextAttemptAt = null; }
    private static string Required(string value, int max, string name) { ArgumentException.ThrowIfNullOrWhiteSpace(value, name); value = value.Trim(); if (value.Length > max) throw new ArgumentOutOfRangeException(name); return value; }
    private static string? Optional(string? value, int max, string name) => string.IsNullOrWhiteSpace(value) ? null : Required(value, max, name);
}

/// <summary>
/// Which events an account also wants by email (P14). In-app notifications always arrive; without a row the
/// defaults apply: every event except new messages.
/// </summary>
public sealed class NotificationPreference : Entity
{
    private NotificationPreference() { }

    public Guid UserId { get; private set; }
    public NotificationEmailEvents EmailEvents { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static NotificationEmailEvents Defaults =>
        NotificationEmailEvents.All & ~NotificationEmailEvents.NewMessage;

    public static NotificationPreference Create(Guid userId, NotificationEmailEvents emailEvents, DateTimeOffset now)
    {
        if (userId == Guid.Empty) throw new ArgumentException("An account is required.", nameof(userId));
        var preference = new NotificationPreference { UserId = userId };
        preference.Change(emailEvents, now);
        return preference;
    }

    public void Change(NotificationEmailEvents emailEvents, DateTimeOffset now)
    {
        if ((emailEvents & ~NotificationEmailEvents.All) != 0) throw new ArgumentException("Unknown event.", nameof(emailEvents));
        EmailEvents = emailEvents;
        UpdatedAt = now;
    }

    public static bool WantsEmail(NotificationEmailEvents emailEvents, NotificationEvent @event) =>
        emailEvents.HasFlag(Flag(@event));

    public static NotificationEmailEvents Flag(NotificationEvent @event) => (NotificationEmailEvents)(1 << (int)@event);
}

/// <summary>The events an account gets by email, one bit per <see cref="NotificationEvent"/>.</summary>
[Flags]
public enum NotificationEmailEvents
{
    None = 0,
    NewWorkout = 1 << (int)NotificationEvent.NewWorkout,
    NewDiet = 1 << (int)NotificationEvent.NewDiet,
    NewProgram = 1 << (int)NotificationEvent.NewProgram,
    ProgramUpdated = 1 << (int)NotificationEvent.ProgramUpdated,
    CheckInRequired = 1 << (int)NotificationEvent.CheckInRequired,
    CheckInReviewed = 1 << (int)NotificationEvent.CheckInReviewed,
    NewMessage = 1 << (int)NotificationEvent.NewMessage,
    SubscriptionExpired = 1 << (int)NotificationEvent.SubscriptionExpired,
    SubscriptionEndingSoon = 1 << (int)NotificationEvent.SubscriptionEndingSoon,
    PlatformPlanEnding = 1 << (int)NotificationEvent.PlatformPlanEnding,
    PlatformPlanEnded = 1 << (int)NotificationEvent.PlatformPlanEnded,
    ClientHandover = 1 << (int)NotificationEvent.ClientHandover,
    FormRequested = 1 << (int)NotificationEvent.FormRequested,
    AutomationProblem = 1 << (int)NotificationEvent.AutomationProblem,
    All = NewWorkout | NewDiet | NewProgram | ProgramUpdated | CheckInRequired | CheckInReviewed | NewMessage | SubscriptionExpired | SubscriptionEndingSoon |
        PlatformPlanEnding | PlatformPlanEnded | ClientHandover | FormRequested | AutomationProblem
}
