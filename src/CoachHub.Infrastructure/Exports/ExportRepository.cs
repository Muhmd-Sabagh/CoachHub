using CoachHub.Application.Common.Tenancy;
using CoachHub.Application.Exports;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.Auditing;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.Clients;
using CoachHub.Domain.Coaches;
using CoachHub.Domain.FitnessTests;
using CoachHub.Domain.FoodTracking;
using CoachHub.Domain.Habits;
using CoachHub.Domain.Progress;
using CoachHub.Domain.Training;
using CoachHub.Domain.WorkoutTracking;
using CoachHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoachHub.Infrastructure.Exports;

/// <summary>
/// Export reads (§51). Every query runs under the caller's tenant filters, so a coach exports only their own clients.
/// Nothing here lifts the filters.
/// </summary>
public sealed class ExportRepository(CoachHubDbContext dbContext, ICurrentUser currentUser) : IExportRepository
{
    public async Task<IReadOnlyList<ExportClient>> ClientsAsync(CancellationToken cancellationToken)
    {
        var clients = await dbContext.Set<Client>().AsNoTracking().Include(x => x.Subscriptions).ToArrayAsync(cancellationToken);
        var coaches = await CoachNamesAsync(clients.Select(x => x.CoachId), cancellationToken);
        return clients.Select(x => new ExportClient(x, coaches.GetValueOrDefault(x.CoachId, string.Empty))).ToArray();
    }

    public async Task<(Client Client, ClientProfile? Profile, string CoachName)?> ClientAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var client = await dbContext.Set<Client>().AsNoTracking().Include(x => x.Subscriptions)
            .SingleOrDefaultAsync(x => x.Id == clientId, cancellationToken);
        if (client is null) return null;
        var profile = await dbContext.Set<ClientProfile>().AsNoTracking().SingleOrDefaultAsync(x => x.ClientId == clientId, cancellationToken);
        var coach = await CoachNamesAsync([client.CoachId], cancellationToken);
        return (client, profile, coach.GetValueOrDefault(client.CoachId, string.Empty));
    }

    public async Task<ExportProgress> ProgressAsync(Guid clientId, CancellationToken cancellationToken) => new(
        await Entries<WeightEntry>(clientId, cancellationToken),
        await Entries<BodyFatEntry>(clientId, cancellationToken),
        await Entries<BodyMeasurement>(clientId, cancellationToken),
        await Entries<SleepEntry>(clientId, cancellationToken),
        await Entries<StepsEntry>(clientId, cancellationToken),
        await Entries<WaterEntry>(clientId, cancellationToken),
        await HabitsAsync(clientId, cancellationToken));

    public async Task<IReadOnlyList<FoodLogEntry>> FoodLogAsync(Guid clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<FoodLogEntry>().AsNoTracking().Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);

    public async Task<(IReadOnlyList<WorkoutSession> Sessions, IReadOnlyDictionary<Guid, string> ExerciseNames)> WorkoutsAsync(
        Guid clientId, CancellationToken cancellationToken)
    {
        var sessions = await dbContext.Set<WorkoutSession>().AsNoTracking().Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);
        var ids = sessions.SelectMany(x => x.Exercises).Select(x => x.ExerciseId).Distinct().ToArray();
        // The catalog filter applies: a previous coach's custom exercise shows without its name after a transfer.
        var exercises = await dbContext.Set<Exercise>().AsNoTracking().Where(x => ids.Contains(x.Id)).ToArrayAsync(cancellationToken);
        var names = (await dbContext.AsSeenAsync(exercises, cancellationToken)).ToDictionary(x => x.Id, x => x.NameEn);
        return (sessions, names);
    }

    public async Task<IReadOnlyList<TestResult>> TestResultsAsync(Guid clientId, CancellationToken cancellationToken) =>
        await dbContext.Set<TestResult>().AsNoTracking().Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<ExportCheckIn>> CheckInsAsync(Guid clientId, CancellationToken cancellationToken)
    {
        var checkIns = await dbContext.Set<CheckIn>().AsNoTracking().Where(x => x.ClientId == clientId).ToArrayAsync(cancellationToken);
        var submissions = checkIns.Select(x => x.SubmissionId).ToArray();
        // Answers belong to the submissions of the client's own check-ins read above.
        var answers = (await dbContext.Set<FormAnswer>().AsNoTracking().Where(x => submissions.Contains(x.FormSubmissionId))
            .ToArrayAsync(cancellationToken)).ToLookup(x => x.FormSubmissionId);
        // The questions of those answers, and nothing else, so the file shows what the client picked.
        var questions = answers.SelectMany(x => x).Select(x => x.FormQuestionId).Distinct().ToArray();
        var options = await dbContext.Set<QuestionOption>().AsNoTracking().Where(x => questions.Contains(x.FormQuestionId)).ToArrayAsync(cancellationToken);
        var formIds = checkIns.Select(x => x.FormDefinitionId).Distinct().ToArray();
        var forms = await dbContext.Set<FormDefinition>().AsNoTracking().Where(x => formIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name, cancellationToken);
        return checkIns.Select(x => new ExportCheckIn(x, forms.GetValueOrDefault(x.FormDefinitionId, "Check-in"), answers[x.SubmissionId].ToArray(), options)).ToArray();
    }

    public async Task RecordAsync(string dataset, Guid? clientId, Guid? coachId, int rows, CancellationToken cancellationToken)
    {
        dbContext.RecordAudit("DataExport", clientId, AuditOperation.Create, coachId ?? currentUser.CoachId, clientId,
            new Dictionary<string, (object? From, object? To)> { ["Dataset"] = (null, dataset), ["Rows"] = (null, rows) });
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<(Habit Habit, HabitLog Log)>> HabitsAsync(Guid clientId, CancellationToken cancellationToken) =>
        (await dbContext.Set<HabitLog>().AsNoTracking().Where(x => x.ClientId == clientId)
            .Join(dbContext.Set<Habit>().AsNoTracking(), log => log.HabitId, habit => habit.Id, (log, habit) => new { habit, log })
            .ToArrayAsync(cancellationToken)).Select(x => (x.habit, x.log)).ToArray();

    private async Task<IReadOnlyList<T>> Entries<T>(Guid clientId, CancellationToken cancellationToken) where T : ProgressEntry =>
        await dbContext.Set<T>().AsNoTracking().Where(x => x.ClientId == clientId).OrderBy(x => x.Date).ToArrayAsync(cancellationToken);

    private async Task<IReadOnlyDictionary<Guid, string>> CoachNamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var distinct = ids.Distinct().ToArray();
        return await dbContext.Set<Coach>().AsNoTracking().Where(x => distinct.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName, cancellationToken);
    }
}
