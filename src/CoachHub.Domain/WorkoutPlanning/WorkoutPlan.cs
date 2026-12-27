using CoachHub.Domain.Common;

namespace CoachHub.Domain.WorkoutPlanning;

public sealed class WorkoutPlan : Entity, ITenantOwned
{
    private WorkoutPlan() { }
    public Guid CoachId { get; private set; }
    public string NameEn { get; private set; } = string.Empty;
    public string? NameAr { get; private set; }
    public Guid? ClientId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    /// <summary>When the plan was given to its client; null without one. It applies to nobody before that.</summary>
    public DateTimeOffset? AssignedAt { get; private set; }

    public static WorkoutPlan Create(Guid coachId, string nameEn, string? nameAr, Guid? clientId, DateTimeOffset createdAt)
    {
        var plan = new WorkoutPlan { CoachId = TenantKey.Required(coachId), CreatedAt = createdAt };
        plan.Update(nameEn, nameAr, clientId, createdAt);
        return plan;
    }

    public void Update(string nameEn, string? nameAr, Guid? clientId, DateTimeOffset at)
    {
        NameEn = WorkoutText.Required(nameEn, 255, nameof(nameEn));
        NameAr = WorkoutText.Optional(nameAr, 255, nameof(nameAr));
        if (clientId == Guid.Empty) throw new ArgumentException("Client identifier cannot be empty.", nameof(clientId));
        SetClient(clientId, at);
    }

    public void Assign(Guid? clientId, DateTimeOffset at)
    {
        if (clientId == Guid.Empty) throw new ArgumentException("Client identifier cannot be empty.", nameof(clientId));
        SetClient(clientId, at);
    }

    private void SetClient(Guid? clientId, DateTimeOffset at)
    {
        if (clientId == ClientId) return;
        if (clientId is { } client) Raise(new PlanAssigned(PlanKind.Workout, Id, client));
        AssignedAt = clientId is null ? null : at;
        ClientId = clientId;
    }
}

internal static class WorkoutText
{
    public static string Required(string value, int maximum, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        var normalized = value.Trim();
        if (normalized.Length > maximum) throw new ArgumentOutOfRangeException(parameter);
        return normalized;
    }
    public static string? Optional(string? value, int maximum, string parameter) =>
        string.IsNullOrWhiteSpace(value) ? null : Required(value, maximum, parameter);
    public static Guid Id(Guid value, string parameter) =>
        value == Guid.Empty ? throw new ArgumentException("Identifier is required.", parameter) : value;
    public static int Order(int value, string parameter) =>
        value < 0 ? throw new ArgumentOutOfRangeException(parameter) : value;
}
