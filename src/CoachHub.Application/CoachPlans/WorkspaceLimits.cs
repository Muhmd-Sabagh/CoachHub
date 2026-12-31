using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Domain.CoachPlans;

namespace CoachHub.Application.CoachPlans;

/// <summary>What a coach's plan lets their workspace do. At a limit nothing new is added; what is there keeps working.</summary>
public interface IWorkspaceLimits
{
    /// <summary>Whether the coach and their clients may change anything; an unknown coach is not this rule's business.</summary>
    Task<bool> CanWriteAsync(Guid coachId, CancellationToken cancellationToken);

    /// <summary>Refuses one more active client over the plan's limit.</summary>
    Task EnsureClientSlotAsync(Guid coachId, CancellationToken cancellationToken);

    /// <summary>Refuses a file that would pass the plan's storage limit.</summary>
    Task EnsureStorageAsync(Guid coachId, long sizeBytes, CancellationToken cancellationToken);
}

public sealed class WorkspaceLimits(ICoachPlanRepository repository, TimeProvider timeProvider) : IWorkspaceLimits
{
    public async Task<bool> CanWriteAsync(Guid coachId, CancellationToken cancellationToken) =>
        await repository.StandingAsync(coachId, cancellationToken) is not { } standing ||
        CoachSubscription.CanWrite(standing.StatusOn(timeProvider.Today()));

    public async Task EnsureClientSlotAsync(Guid coachId, CancellationToken cancellationToken)
    {
        if ((await repository.StandingAsync(coachId, cancellationToken))?.MaxActiveClients is not { } limit) return;
        if (await repository.CountActiveClientsAsync(coachId, cancellationToken) >= limit)
            throw new ConflictException($"The plan allows {limit} active clients. Deactivate a client or ask for a larger plan.");
    }

    public async Task EnsureStorageAsync(Guid coachId, long sizeBytes, CancellationToken cancellationToken)
    {
        if (await repository.StandingAsync(coachId, cancellationToken) is not { StorageGigabytes: { } gigabytes }) return;
        var limit = (long)(gigabytes * 1024 * 1024 * 1024);
        if (await repository.SumStorageAsync(coachId, cancellationToken) + sizeBytes > limit)
            throw new ConflictException($"The file does not fit: the coach's plan includes {gigabytes:0.##} GB of storage. Delete files or ask for a larger plan.");
    }
}
