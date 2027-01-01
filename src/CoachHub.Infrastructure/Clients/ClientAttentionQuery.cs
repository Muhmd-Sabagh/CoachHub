using System.Linq.Expressions;
using CoachHub.Application.Clients;
using CoachHub.Application.Common.Models;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.Clients;
using CoachHub.Domain.FitnessTests;
using CoachHub.Domain.FoodTracking;
using CoachHub.Domain.Habits;
using CoachHub.Domain.Progress;
using CoachHub.Domain.Settings;
using CoachHub.Domain.WorkoutTracking;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Clients;

/// <summary>
/// Which clients need the coach's attention (P24): a subscription that ends soon, and a client who went quiet. The client
/// list, its filters, the dashboard's counts and the notifications all use these two queries, so they always agree.
/// </summary>
internal static class ClientAttentionQuery
{
    /// <summary>
    /// Active clients whose running subscription ends within the coach's ending-soon days, with no other one from the same
    /// coach that continues after it.
    /// </summary>
    public static IQueryable<Client> EndsSoon(this IQueryable<Client> clients, CoachHubDbContext dbContext, DateOnly today) =>
        clients.Where(client => client.IsActive && client.Subscriptions.Any(s =>
            s.CoachId == client.CoachId && s.StartDate <= today && s.SuspendedAt == null && s.EndDate > today &&
            s.EndDate <= today.AddDays(dbContext.Set<CoachSettings>().Where(x => x.CoachId == client.CoachId)
                .Select(x => (int?)x.EndingSoonDays).FirstOrDefault() ?? CoachSettings.DefaultEndingSoonDays) &&
            !client.Subscriptions.Any(other => other.CoachId == client.CoachId && other.EndDate > s.EndDate)));

    /// <summary>
    /// Active clients who recorded nothing for the coach's quiet days. Left out: who joined, or first subscribed, within
    /// that time, and who has no running subscription when the coach sells them.
    /// </summary>
    public static IQueryable<Client> Quiet(this IQueryable<Client> clients, CoachHubDbContext dbContext, TimeProvider time, DateOnly today)
    {
        var activity = Activity(dbContext);
        var midnight = time.StartOf(today);
        return clients.Where(client => client.IsActive)
            .Select(client => new
            {
                Client = client,
                Days = dbContext.Set<CoachSettings>().Where(x => x.CoachId == client.CoachId)
                    .Select(x => (int?)x.QuietDays).FirstOrDefault() ?? CoachSettings.DefaultQuietDays
            })
            .Where(x => x.Client.JoinDate <= today.AddDays(-x.Days) &&
                (!dbContext.Set<Subscription>().Any(s => s.CoachId == x.Client.CoachId) ||
                    x.Client.Subscriptions.Any(s => s.CoachId == x.Client.CoachId && s.StartDate <= today && s.EndDate > today && s.SuspendedAt == null) &&
                    x.Client.Subscriptions.Any(s => s.CoachId == x.Client.CoachId && s.StartDate <= today.AddDays(-x.Days))) &&
                !activity.Any(a => a.ClientId == x.Client.Id && a.At >= midnight.AddDays(1 - x.Days)))
            .Select(x => x.Client);
    }

    public static async Task<IReadOnlyDictionary<Guid, ClientAttention>> RunAsync(
        CoachHubDbContext dbContext, TimeProvider time, IReadOnlyCollection<Guid> clientIds, DateOnly today, CancellationToken cancellationToken)
    {
        if (clientIds.Count == 0) return new Dictionary<Guid, ClientAttention>();
        var clients = dbContext.Set<Client>().AsNoTracking().Where(x => clientIds.Contains(x.Id));
        var endsOn = await clients.Select(x => new
        {
            x.Id, EndsOn = x.Subscriptions.Where(s => s.CoachId == x.CoachId).Max(s => (DateOnly?)s.EndDate)
        }).ToDictionaryAsync(x => x.Id, x => x.EndsOn, cancellationToken);
        var endsSoon = (await clients.EndsSoon(dbContext, today).Select(x => x.Id).ToArrayAsync(cancellationToken)).ToHashSet();
        var quiet = (await clients.Quiet(dbContext, time, today).Select(x => x.Id).ToArrayAsync(cancellationToken)).ToHashSet();
        var last = await Activity(dbContext).Where(x => clientIds.Contains(x.ClientId)).GroupBy(x => x.ClientId)
            .Select(x => new { ClientId = x.Key, At = x.Max(a => a.At) }).ToDictionaryAsync(x => x.ClientId, x => x.At, cancellationToken);
        return endsOn.ToDictionary(x => x.Key, x => new ClientAttention(x.Value, endsSoon.Contains(x.Key),
            last.TryGetValue(x.Key, out var at) ? time.DayOf(at) : null, quiet.Contains(x.Key)));
    }

    /// <summary>
    /// Everything a client records: food, workouts, body and lifestyle entries, habits, photos, check-ins, and the fitness tests
    /// they entered. The time is when it was recorded, not the day it is about. Chat and signing in do not count.
    /// </summary>
    private static IQueryable<ClientActivity> Activity(CoachHubDbContext dbContext)
    {
        IQueryable<ClientActivity> Of<T>(Expression<Func<T, ClientActivity>> row) where T : class => dbContext.Set<T>().AsNoTracking().Select(row);
        IQueryable<ClientActivity> Progress<T>() where T : ProgressEntry => Of<T>(x => new ClientActivity { ClientId = x.ClientId, At = x.UpdatedAt });
        return Of<FoodLogEntry>(x => new ClientActivity { ClientId = x.ClientId, At = x.UpdatedAt })
            .Concat(Of<WorkoutSession>(x => new ClientActivity { ClientId = x.ClientId, At = x.UpdatedAt }))
            .Concat(Progress<WeightEntry>()).Concat(Progress<BodyFatEntry>()).Concat(Progress<BodyMeasurement>())
            .Concat(Progress<SleepEntry>()).Concat(Progress<StepsEntry>()).Concat(Progress<WaterEntry>())
            .Concat(Of<HabitLog>(x => new ClientActivity { ClientId = x.ClientId, At = x.UpdatedAt }))
            .Concat(Of<ProgressPhoto>(x => new ClientActivity { ClientId = x.ClientId, At = x.CreatedAt }))
            .Concat(Of<CheckIn>(x => new ClientActivity { ClientId = x.ClientId, At = x.SubmittedAt }))
            .Concat(dbContext.Set<TestResult>().AsNoTracking().Where(x => x.RecordedBy == TestRecorder.Client)
                .Select(x => new ClientActivity { ClientId = x.ClientId, At = x.CreatedAt }));
    }

    private sealed class ClientActivity
    {
        public Guid ClientId { get; init; }
        public DateTimeOffset At { get; init; }
    }
}
