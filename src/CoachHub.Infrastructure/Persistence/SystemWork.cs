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
}
