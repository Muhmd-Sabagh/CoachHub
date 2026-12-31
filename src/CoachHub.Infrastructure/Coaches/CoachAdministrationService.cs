using CoachHub.Application.Auth;
using CoachHub.Application.Auth.Sessions;
using CoachHub.Application.Coaches;
using CoachHub.Application.CoachPlans;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Localization;
using CoachHub.Application.Common.Models;
using CoachHub.Application.Communications;
using CoachHub.Application.Exports;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.Auth;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.Communications;
using CoachHub.Domain.Media;
using CoachHub.Infrastructure.Auth;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.CoachPlans;
using CoachHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Coaches;

/// <summary>Administrator management of coaches (tenants) and their login accounts (§2 Admin, §56).</summary>
public sealed class CoachAdministrationService(
    CoachHubDbContext db,
    UserManager<User> users,
    RoleManager<Role> roles,
    SessionService sessions,
    InvitationLinks invitations,
    NotificationService notifications,
    CoachPlanService plans,
    TimeProvider timeProvider) : ICoachAdministrationService
{
    public async Task<PagedResult<CoachResponse>> ListAsync(CoachQuery query, CancellationToken cancellationToken)
    {
        query = query.Normalize();
        var coaches = Filter(query);
        var total = await coaches.LongCountAsync(cancellationToken);
        var page = await coaches.OrderBy(coach => coach.DisplayName).ThenBy(coach => coach.Id)
            .Skip((query.PageNumber - 1) * query.PageSize).Take(query.PageSize)
            .ToArrayAsync(cancellationToken);
        return new(await MapAsync(page, cancellationToken), query.PageNumber, query.PageSize, total);
    }

    public async Task<ExportFile> ExportAsync(CancellationToken cancellationToken)
    {
        var coaches = await db.Set<Coach>().AsNoTracking().OrderBy(coach => coach.DisplayName).ThenBy(coach => coach.Id)
            .ToArrayAsync(cancellationToken);
        var rows = await MapAsync(coaches, cancellationToken);
        var content = Csv.Write(
            CsvHeaders.Localize(["Coach", "Email", "Active", "Clients", "Storage (MB)", "Last sign-in (UTC)", "Created", "Plan", "Plan status", "Plan ends"]),
            rows.Select(row => new object?[]
            {
                row.DisplayName, row.Email, row.IsActive, row.ClientCount, row.StorageBytes / (1024m * 1024m),
                row.LastLoginAt, row.CreatedAt, row.PlanNameEn, row.PlanStatus, row.PlanEndsOn
            }));
        db.RecordAudit("DataExport", null, AuditOperation.Create, null, null,
            new Dictionary<string, (object? From, object? To)> { ["Dataset"] = (null, "Coaches"), ["Rows"] = (null, rows.Count) });
        await db.SaveChangesAsync(cancellationToken);
        return new ExportFile(content, $"coaches-{timeProvider.Today():yyyy-MM-dd}.csv", "text/csv");
    }

    public async Task<CoachResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await MapAsync([await FindRequiredAsync(id, cancellationToken)], cancellationToken))[0];

    public async Task<CoachResponse> CreateAsync(CoachCreateInput input, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(input.DisplayName)) errors["displayName"] = ["A display name is required."];
        else if (input.DisplayName.Trim().Length > 200) errors["displayName"] = ["Display name cannot exceed 200 characters."];
        if (string.IsNullOrWhiteSpace(input.Email)) errors["email"] = ["An email address is required."];
        if (errors.Count > 0) throw new ValidationException(errors);

        await invitations.EnsureFreeAsync(input.Email.Trim(), null);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var coach = Coach.Create(input.DisplayName, timeProvider.GetUtcNow());
        db.Add(coach);
        if (input.PlanId is { } planId) await plans.StartAsync(coach.Id, planId, input.TrialDays, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        var user = new User
        {
            UserName = AccountRules.UserName(input.UserName, input.Email),
            Email = input.Email.Trim(),
            EmailConfirmed = true,
            DisplayName = coach.DisplayName,
            IsActive = true,
            CoachId = coach.Id,
            LockoutEnabled = true
        };
        AccountRules.Ensure(await users.CreateAsync(user));
        await AccountRules.EnsureRoleAsync(roles, AuthRoles.Coach);
        AccountRules.Ensure(await users.AddToRoleAsync(user, AuthRoles.Coach));
        await SendInvitationAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (await MapAsync([coach], cancellationToken))[0];
    }

    public async Task<CoachResponse> InviteAsync(Guid id, CancellationToken cancellationToken)
    {
        var coach = await FindRequiredAsync(id, cancellationToken);
        if (!coach.IsActive) throw new ConflictException("Activate the coach before inviting them.");
        var user = await users.Users.SingleOrDefaultAsync(account => account.CoachId == coach.Id, cancellationToken)
            ?? throw new ConflictException("The coach has no login account.");
        if (await users.HasPasswordAsync(user))
            throw new ConflictException("The coach already set a password; they can use “Forgot password” if needed.");
        await SendInvitationAsync(user, cancellationToken);
        return (await MapAsync([coach], cancellationToken))[0];
    }

    /// <summary>Platform mail, under the platform's brand. The coach chose no language yet, so it follows the administrator's.</summary>
    private async Task SendInvitationAsync(User user, CancellationToken cancellationToken)
    {
        var language = user.PreferredLanguage ?? UiCulture.Current;
        await notifications.SchedulePlatformAsync(new(null, NotificationChannel.Email, user.Email!,
            Messages.Text("notice.coachInvitation.title", language),
            Messages.Text("notice.coachInvitation.body", language, user.DisplayName, await invitations.CreateAsync(user)), null), cancellationToken);
    }

    public async Task<CoachResponse> UpdateAsync(Guid id, CoachUpdateInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.DisplayName) || input.DisplayName.Trim().Length > 200)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["displayName"] = ["A display name of at most 200 characters is required."]
            });

        var coach = await FindRequiredAsync(id, cancellationToken);
        coach.Update(input.DisplayName, input.IsActive);
        var user = await users.Users.SingleOrDefaultAsync(account => account.CoachId == coach.Id, cancellationToken);
        if (user is not null)
        {
            user.DisplayName = coach.DisplayName;
            user.IsActive = coach.IsActive;
            AccountRules.Ensure(await users.UpdateAsync(user));
        }
        await db.SaveChangesAsync(cancellationToken);
        if (!coach.IsActive && user is not null)
            await sessions.RevokeAllAsync(user.Id, null, SessionEndReason.AccountDisabled, cancellationToken);
        return (await MapAsync([coach], cancellationToken))[0];
    }

    private async Task<Coach> FindRequiredAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Set<Coach>().SingleOrDefaultAsync(coach => coach.Id == id, cancellationToken)
        ?? throw new NotFoundException("Coach", id);

    private IQueryable<Coach> Filter(CoachQuery query)
    {
        var coaches = db.Set<Coach>().AsNoTracking();
        if (query.SearchTerm is { } term) coaches = coaches.Where(coach => coach.DisplayName.Contains(term));
        if (query.IsActive.HasValue) coaches = coaches.Where(coach => coach.IsActive == query.IsActive.Value);
        if (query.PlanStatus is { } status) coaches = coaches.WithPlanStatus(db, status, timeProvider.Today());
        return coaches;
    }

    private async Task<IReadOnlyList<CoachResponse>> MapAsync(IReadOnlyList<Coach> coaches, CancellationToken cancellationToken)
    {
        var ids = coaches.Select(coach => (Guid?)coach.Id).ToArray();
        var accounts = await users.Users.AsNoTracking().Where(account => ids.Contains(account.CoachId))
            .ToDictionaryAsync(account => account.CoachId!.Value, cancellationToken);
        // Deliberately across tenants (P25): the administrator's own scope holds no coach's rows. Only totals per coach
        // leave these queries, never a client or a file.
        var clients = await db.Set<Client>().IgnoreQueryFilters().Where(client => ids.Contains(client.CoachId))
            .GroupBy(client => client.CoachId).Select(group => new { CoachId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.CoachId, group => group.Count, cancellationToken);
        var storage = await db.Set<MediaAsset>().IgnoreQueryFilters().Where(media => ids.Contains(media.CoachId))
            .GroupBy(media => media.CoachId!.Value).Select(group => new { CoachId = group.Key, Bytes = group.Sum(media => media.SizeBytes) })
            .ToDictionaryAsync(group => group.CoachId, group => group.Bytes, cancellationToken);
        var ownIds = coaches.Select(coach => coach.Id).ToArray();
        var subscriptions = await db.Set<CoachSubscription>().AsNoTracking().Where(plan => ownIds.Contains(plan.CoachId))
            .ToDictionaryAsync(plan => plan.CoachId, cancellationToken);
        var today = timeProvider.Today();
        return coaches.Select(coach =>
        {
            var account = accounts.GetValueOrDefault(coach.Id);
            var plan = subscriptions.GetValueOrDefault(coach.Id);
            return new CoachResponse(coach.Id, coach.DisplayName, coach.IsActive, coach.CreatedAt, account?.Id, account?.Email,
                account?.UserName, clients.GetValueOrDefault(coach.Id), storage.GetValueOrDefault(coach.Id), account?.LastLoginAt,
                account is { PasswordHash: null },
                CoachSubscription.StatusOn(today, coach.IsActive, plan?.EndsOn, plan?.IsTrial ?? false),
                plan?.PlanNameEn, plan?.PlanNameAr, plan?.EndsOn);
        }).ToArray();
    }
}
