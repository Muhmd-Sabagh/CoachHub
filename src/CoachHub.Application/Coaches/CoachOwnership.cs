using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;

namespace CoachHub.Application.Coaches;

/// <summary>
/// Decides which coach owns a new record. Records derived from an existing one (a client's
/// subscription, an invoice's payment) take their coach from that record instead.
/// </summary>
public sealed class CoachOwnership(ICurrentUser currentUser)
{
    /// <summary>A coach creates records in their own workspace; nobody else creates coach-owned records (P25).</summary>
    public Guid ForNewRecord() =>
        currentUser is { Scope: TenantScope.Coach, CoachId: { } own }
            ? own
            : throw new ForbiddenException("Only coaches can create coach-owned records.");

    /// <summary>The owner of a new catalog entry: the platform (null) for an administrator, otherwise the coach.</summary>
    public Guid? ForNewCatalogEntry() => currentUser.Scope == TenantScope.Platform ? null : ForNewRecord();

    /// <summary>Rejects references that cross from one coach's records to another's.</summary>
    public static void EnsureSameCoach(Guid ownerCoachId, Guid referencedCoachId, string field, string message)
    {
        if (ownerCoachId != referencedCoachId)
        {
            throw new ValidationException(new Dictionary<string, string[]> { [field] = [message] });
        }
    }
}
