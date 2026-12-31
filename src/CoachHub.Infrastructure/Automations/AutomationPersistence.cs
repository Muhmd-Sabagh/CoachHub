using CoachHub.Application.Automations;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.Automations;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.CoachPlans;
using CoachHub.Domain.DietPlanning;
using CoachHub.Domain.WorkoutPlanning;
using CoachHub.Infrastructure.Auth.Persistence;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoachHub.Infrastructure.Automations;

public sealed class AutomationConfiguration : IEntityTypeConfiguration<Automation>
{
    public void Configure(EntityTypeBuilder<Automation> builder)
    {
        builder.ToTable("Automations");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Automation.MaximumNameLength).IsRequired();
        builder.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.AutomationId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AutomationStepConfiguration : IEntityTypeConfiguration<AutomationStep>
{
    public void Configure(EntityTypeBuilder<AutomationStep> builder)
    {
        builder.ToTable("AutomationSteps");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Text).HasMaxLength(AutomationAction.MaximumTextLength);
        builder.Property(x => x.DueWeekday).HasConversion<string>().HasMaxLength(10);
        builder.Ignore(x => x.Action);
    }
}

public sealed class AutomationRunConfiguration : IEntityTypeConfiguration<AutomationRun>
{
    public void Configure(EntityTypeBuilder<AutomationRun> builder)
    {
        builder.ToTable("AutomationRuns");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(Automation.MaximumNameLength).IsRequired();
        builder.Ignore(x => x.Status);
        // The coach stopping it and the background pass moving it on at the same moment: one of them wins.
        builder.Property<byte[]>("RowVersion").IsRowVersion();
        // A client is on the same automatic steps once at a time.
        builder.HasIndex(x => new { x.ClientId, x.AutomationId }).IsUnique().HasFilter("[EndedAt] IS NULL");
        builder.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(x => x.Steps).WithOne().HasForeignKey(x => x.AutomationRunId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AutomationRunStepConfiguration : IEntityTypeConfiguration<AutomationRunStep>
{
    public void Configure(EntityTypeBuilder<AutomationRunStep> builder)
    {
        builder.ToTable("AutomationRunSteps");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(x => x.Text).HasMaxLength(AutomationAction.MaximumTextLength);
        builder.Property(x => x.DueWeekday).HasConversion<string>().HasMaxLength(10);
        builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(10).IsRequired();
        builder.Property(x => x.Problem).HasConversion<string>().HasMaxLength(20);
        // Two processes reaching the same step: one of them does its work.
        builder.Property<byte[]>("RowVersion").IsRowVersion();
        builder.Ignore(x => x.Action);
        builder.HasIndex(x => x.DueAt).HasFilter("[Status] = 'Pending'");
    }
}

public sealed class AutomationRepository(CoachHubDbContext dbContext) : IAutomationRepository
{
    /// <summary>One pass runs at most this many steps; the rest follow in the next.</summary>
    private const int StepsPerPass = 500;

    public async Task<IReadOnlyList<Automation>> ListAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<Automation>().AsNoTracking().Include(x => x.Steps).OrderBy(x => x.Name).ToArrayAsync(cancellationToken);

    public Task<Automation?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<Automation>().Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Automation>> ListForNewClientsAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<Automation>().AsNoTracking().Include(x => x.Steps).Where(x => x.IsActive && x.StartsForNewClients)
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, int>> CountClientsAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<AutomationRun>().Where(x => x.EndedAt == null).GroupBy(x => x.AutomationId)
            .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, AutomationTarget>> TargetsAsync(
        IReadOnlyCollection<AutomationAction> actions, CancellationToken cancellationToken)
    {
        Guid[] Plans(AutomationStepKind kind) => actions.Where(x => x.Kind == kind).Select(x => x.PlanId!.Value).Distinct().ToArray();
        Guid[] Forms(AutomationStepKind kind) => actions.Where(x => x.Kind == kind).Select(x => x.FormDefinitionId!.Value).Distinct().ToArray();
        var targets = new List<AutomationTarget>();
        if (Plans(AutomationStepKind.GiveDietPlan) is { Length: > 0 } diets)
            targets.AddRange(await dbContext.Set<DietPlan>().Where(x => diets.Contains(x.Id) && x.ClientId == null)
                .Select(x => new AutomationTarget(x.Id, x.NameEn, x.NameAr)).ToArrayAsync(cancellationToken));
        if (Plans(AutomationStepKind.GiveWorkoutPlan) is { Length: > 0 } workouts)
            targets.AddRange(await dbContext.Set<WorkoutPlan>().Where(x => workouts.Contains(x.Id) && x.ClientId == null)
                .Select(x => new AutomationTarget(x.Id, x.NameEn, x.NameAr)).ToArrayAsync(cancellationToken));
        var asked = Forms(AutomationStepKind.AskForm);
        var checkIns = Forms(AutomationStepKind.StartCheckIns);
        if (asked.Length + checkIns.Length > 0)
            targets.AddRange(await dbContext.Set<FormDefinition>()
                .Where(x => !x.IsArchived &&
                    (asked.Contains(x.Id) && x.FormType != AssessmentFormType.CheckIn || checkIns.Contains(x.Id) && x.FormType == AssessmentFormType.CheckIn) &&
                    dbContext.Set<FormVersion>().Any(version => version.FormDefinitionId == x.Id && version.Status == FormVersionStatus.Published))
                .Select(x => new AutomationTarget(x.Id, x.Name, null)).ToArrayAsync(cancellationToken));
        return targets.ToDictionary(x => x.Id);
    }

    public Task<Client?> FindClientAsync(Guid clientId, CancellationToken cancellationToken) =>
        dbContext.Set<Client>().SingleOrDefaultAsync(x => x.Id == clientId, cancellationToken);

    public Task<bool> HasJoinedAsync(Guid clientId, CancellationToken cancellationToken) =>
        dbContext.Set<User>().AnyAsync(x => x.ClientId == clientId && x.IsActive && x.PasswordHash != null, cancellationToken);

    public async Task<IReadOnlyList<AutomationRun>> ListRunsAsync(Guid clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<AutomationRun>().AsNoTracking().Include(x => x.Steps).Where(x => x.ClientId == clientId)
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).ToArrayAsync(cancellationToken);

    public Task<AutomationRun?> FindRunAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Set<AutomationRun>().Include(x => x.Steps).SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<bool> IsOnAsync(Guid clientId, Guid automationId, CancellationToken cancellationToken) =>
        dbContext.Set<AutomationRun>().AnyAsync(x => x.ClientId == clientId && x.AutomationId == automationId && x.EndedAt == null, cancellationToken);

    public async Task<IReadOnlyList<AutomationRun>> ListOfInactiveClientsAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<AutomationRun>()
            .Where(x => x.EndedAt == null && dbContext.Set<Client>().Any(client => client.Id == x.ClientId && !client.IsActive))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<AutomationRun>> ListReadyToStartAsync(DateOnly today, CancellationToken cancellationToken) =>
        await dbContext.Set<AutomationRun>().Include(x => x.Steps)
            .Where(x => x.EndedAt == null && x.StartedOn == null && WritableCoaches(today).Contains(x.CoachId) &&
                dbContext.Set<Client>().Any(client => client.Id == x.ClientId && client.IsActive) &&
                dbContext.Set<User>().Any(user => user.ClientId == x.ClientId && user.IsActive && user.PasswordHash != null))
            .ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<DueAutomationStep>> ListDueAsync(Guid? runId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var coaches = WritableCoaches(DateOnly.FromDateTime(now.UtcDateTime));
        return await dbContext.Set<AutomationRunStep>()
            .Where(x => x.Status == AutomationStepStatus.Pending && x.DueAt <= now && (runId == null || x.AutomationRunId == runId))
            .Where(x => coaches.Contains(x.CoachId) &&
                dbContext.Set<AutomationRun>().Any(run => run.Id == x.AutomationRunId && run.EndedAt == null) &&
                dbContext.Set<Client>().Any(client => client.Id == x.ClientId && client.IsActive))
            .OrderBy(x => x.DueAt).ThenBy(x => x.AutomationRunId).ThenBy(x => x.Order).Take(StepsPerPass)
            .Select(x => new DueAutomationStep(x.AutomationRunId, x.Id, x.CoachId)).ToArrayAsync(cancellationToken);
    }

    public void Add(Automation automation) => dbContext.Add(automation);
    public void Add(AutomationRun run) => dbContext.Add(run);
    public void Remove(Automation automation) => dbContext.Remove(automation);
    public Task SaveChangesAsync(CancellationToken cancellationToken) => dbContext.SaveChangesAsync(cancellationToken);

    /// <summary>Coaches who may sign in and whose plan and its days of grace (P26) are not over.</summary>
    private IQueryable<Guid> WritableCoaches(DateOnly today)
    {
        var endedBy = today.AddDays(-CoachSubscription.GraceDays);
        return dbContext.Set<Coach>().Where(coach => coach.IsActive &&
            !dbContext.Set<CoachSubscription>().Any(plan => plan.CoachId == coach.Id && plan.EndsOn <= endedBy)).Select(coach => coach.Id);
    }
}

/// <summary>Runs the automatic steps that are due every ten minutes (P31). One process at a time (<see cref="WorkerPass"/>).</summary>
public sealed class AutomationWorker(IServiceScopeFactory scopes, ILogger<AutomationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await WorkerPass.RunAsync(scopes, nameof(AutomationWorker), logger,
                    (services, token) => services.GetRequiredService<AutomationRunner>().RunAsync(token), stoppingToken);
            }
            // A timeout inside the pass also surfaces as a cancellation; letting it out would stop the whole API.
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogError(ex, "Automatic steps pass failed."); }
            await timer.WaitForNextTickAsync(stoppingToken);
        }
    }
}
