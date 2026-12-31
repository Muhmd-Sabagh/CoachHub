using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>A new scope, so the request's own services stay inside the caller's tenant.</summary>
public sealed class SystemWork(IServiceScopeFactory scopes) : ISystemWork
{
    public async Task<TResult> RunAsync<TService, TResult>(Func<TService, Task<TResult>> work) where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SystemWorkScope>().IsActive = true;
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task<TResult> RunAsCoachAsync<TService, TResult>(Guid coachId, Guid userId, Func<TService, Task<TResult>> work) where TService : notnull
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<SystemWorkScope>().Coach = (coachId, userId);
        try
        {
            return await work(scope.ServiceProvider.GetRequiredService<TService>());
        }
        catch (Exception exception) when (DatabaseConflicts.IsConflict(exception))
        {
            throw new ConflictException("The entry was changed at the same time. Reload and try again.");
        }
    }
}
