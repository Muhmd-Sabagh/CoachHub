using CoachHub.Application.Coaches;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common.Tenancy;
using CoachHub.Domain.Coaches;

namespace CoachHub.Application.Tests;

internal sealed class FakeCurrentUser(
    TenantScope scope,
    Guid? coachId = null,
    Guid? clientId = null,
    bool isAdministrator = false) : ICurrentUser
{
    public Guid? UserId { get; } = Guid.NewGuid();
    public string? DisplayName => "Test user";
    public string? Role => isAdministrator ? "Administrator" : scope.ToString();
    public TenantScope Scope => scope;
    public Guid? CoachId => coachId;
    public Guid? ClientId => clientId;
    public bool IsAdministrator => isAdministrator;

    public static FakeCurrentUser Administrator() => new(TenantScope.Platform, isAdministrator: true);
    public static FakeCurrentUser ForCoach(Guid coachId) => new(TenantScope.Coach, coachId);
}

internal sealed class FakeCoachRepository(params Coach[] coaches) : ICoachRepository
{
    public Task<Coach?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(coaches.SingleOrDefault(coach => coach.Id == id));
}

internal static class TestTenancy
{
    public static readonly Guid CoachId = Guid.NewGuid();

    /// <summary>Ownership as seen by a signed-in coach: new records belong to <see cref="CoachId"/>.</summary>
    public static CoachOwnership CoachOwnership() =>
        new(FakeCurrentUser.ForCoach(CoachId));
}

/// <summary>A coach without a plan: no limits. Tests set <see cref="Refuse"/> for a coach at theirs.</summary>
internal sealed class FakeWorkspaceLimits : IWorkspaceLimits
{
    public Exception? Refuse { get; init; }

    public Task<bool> CanWriteAsync(Guid coachId, CancellationToken cancellationToken) => Task.FromResult(true);
    public Task EnsureClientSlotAsync(Guid coachId, CancellationToken cancellationToken) => Answer();
    public Task EnsureStorageAsync(Guid coachId, long sizeBytes, CancellationToken cancellationToken) => Answer();

    private Task Answer() => Refuse is null ? Task.CompletedTask : Task.FromException(Refuse);
}
