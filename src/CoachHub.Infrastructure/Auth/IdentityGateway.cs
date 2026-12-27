using CoachHub.Application.Auth;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Auth;

public sealed class IdentityGateway(UserManager<User> userManager, CoachHubDbContext db) : IIdentityGateway
{
    public async Task<AuthenticatedUser?> AuthenticateAsync(
        string login,
        string password,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var user = await userManager.FindByEmailAsync(login) ?? await userManager.FindByNameAsync(login);
        if (user is null || !user.IsActive || await userManager.IsLockedOutAsync(user))
        {
            return null;
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user);
            return null;
        }

        var coachId = await ResolveCoachAsync(user, cancellationToken);
        if (user.CoachId.HasValue && coachId is null)
        {
            return null;
        }

        var current = await RecordSignInAsync(user);
        return current is null ? null : await ToAuthenticatedUserAsync(current, coachId);
    }

    /// <summary>
    /// Clears the failed attempts and stores the time. Someone may sign in on two devices at once: the second save finds
    /// a newer account row, so it reads the account again. The bookkeeping never refuses a correct password, but a
    /// password or access change in the meantime does (null).
    /// </summary>
    private async Task<User?> RecordSignInAsync(User user)
    {
        const int attempts = 5;
        var securityStamp = user.SecurityStamp;
        for (var attempt = 1; ; attempt++)
        {
            user.AccessFailedCount = 0;
            user.LastLoginAt = DateTimeOffset.UtcNow;
            var saved = await userManager.UpdateAsync(user);
            if (saved.Succeeded) return user;

            // Drop the refused change, or the next save on this context would fail on it again.
            db.ChangeTracker.Clear();
            var current = await userManager.FindByIdAsync(user.Id.ToString());
            if (current is null || !current.IsActive || current.SecurityStamp != securityStamp) return null;
            if (attempt == attempts) return current;
            user = current;
        }
    }

    public async Task<AuthenticatedUser?> FindActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // A lockout only throttles password guessing; it does not end sessions that already exist,
        // otherwise anyone could sign a user out by mistyping their password five times.
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive) return null;

        var coachId = await ResolveCoachAsync(user, cancellationToken);
        if (user.CoachId.HasValue && coachId is null) return null;
        return await ToAuthenticatedUserAsync(user, coachId);
    }

    private async Task<AuthenticatedUser> ToAuthenticatedUserAsync(User user, Guid? coachId)
    {
        var roles = await userManager.GetRolesAsync(user);
        return new AuthenticatedUser(
            user.Id,
            user.Email ?? user.UserName ?? string.Empty,
            user.DisplayName,
            roles.ToArray(),
            coachId,
            user.ClientId,
            user.PreferredLanguage);
    }

    /// <summary>
    /// The coach whose tenant the login works in: its own coach for Coach accounts (only while
    /// that coach is active), or the client's current coach for Client accounts.
    /// </summary>
    private async Task<Guid?> ResolveCoachAsync(User user, CancellationToken cancellationToken)
    {
        if (user.CoachId is { } coachId)
        {
            return await db.Set<Coach>().AsNoTracking()
                .AnyAsync(coach => coach.Id == coachId && coach.IsActive, cancellationToken)
                ? coachId
                : null;
        }

        if (user.ClientId is { } clientId)
        {
            return await db.Set<Client>().IgnoreQueryFilters().AsNoTracking()
                .Where(client => client.Id == clientId)
                .Select(client => (Guid?)client.CoachId)
                .SingleOrDefaultAsync(cancellationToken);
        }

        return null;
    }
}
