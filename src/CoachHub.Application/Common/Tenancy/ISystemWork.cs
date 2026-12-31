namespace CoachHub.Application.Common.Tenancy;

/// <summary>
/// Runs one step of a signed-in person's request as system work: a service in its own scope, without the tenant filters
/// and save guard, while the audit trail still names the person. Only for work that spans two coaches by nature, which
/// is the client handover (P29). The service must check by itself that the caller may do it.
/// </summary>
public interface ISystemWork
{
    Task<TResult> RunAsync<TService, TResult>(Func<TService, Task<TResult>> work) where TService : notnull;
}

/// <summary>Whether the current scope runs system work; set only by the <see cref="ISystemWork"/> implementation.</summary>
public sealed class SystemWorkScope
{
    public bool IsActive { get; set; }
}
