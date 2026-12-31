namespace CoachHub.Application.Common.Tenancy;

/// <summary>
/// Work in its own scope that does not run as the caller.
/// </summary>
public interface ISystemWork
{
    /// <summary>
    /// Runs one step of a signed-in person's request without the tenant filters and save guard, while the audit trail
    /// still names the person. Only for work that spans two coaches by nature, which is the client handover (P29). The
    /// service must check by itself that the caller may do it.
    /// </summary>
    Task<TResult> RunAsync<TService, TResult>(Func<TService, Task<TResult>> work) where TService : notnull;

    /// <summary>
    /// Runs work a coach set up earlier, such as an automatic step (P31), as that coach: the tenant filters, the save
    /// guard and the coach's version of default foods apply as in the coach's own request. Only for work the coach
    /// asked for. A change that lost against another one at the same moment is a <see cref="Exceptions.ConflictException"/>.
    /// </summary>
    Task<TResult> RunAsCoachAsync<TService, TResult>(Guid coachId, Guid userId, Func<TService, Task<TResult>> work) where TService : notnull;
}

/// <summary>On whose behalf the current scope runs; set only by the <see cref="ISystemWork"/> implementation.</summary>
public sealed class SystemWorkScope
{
    public bool IsActive { get; set; }

    /// <summary>The coach the scope works for, and their account.</summary>
    public (Guid CoachId, Guid UserId)? Coach { get; set; }
}
