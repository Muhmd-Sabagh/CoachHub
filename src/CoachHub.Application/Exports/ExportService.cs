using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using CoachHub.Application.Assessments;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Common.Models;
using CoachHub.Domain.Assessments;
using CoachHub.Domain.CheckIns;
using CoachHub.Domain.Clients;
using CoachHub.Domain.FitnessTests;
using CoachHub.Domain.FoodTracking;
using CoachHub.Domain.Habits;
using CoachHub.Domain.Progress;
using CoachHub.Domain.WorkoutTracking;

namespace CoachHub.Application.Exports;

/// <summary>What a coach exports for one client (§51); <see cref="All"/> is every dataset in one ZIP.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ClientExport>))]
public enum ClientExport
{
    Client,
    Progress,
    Nutrition,
    Workouts,
    CheckIns,
    /// <summary>Mobility, strength and endurance test results (P20).</summary>
    Tests,
    All
}

public sealed record ExportFile(byte[] Content, string FileName, string ContentType);

public sealed record ExportClient(Client Client, string CoachName);

public sealed record ExportProgress(
    IReadOnlyList<WeightEntry> Weights, IReadOnlyList<BodyFatEntry> BodyFat, IReadOnlyList<BodyMeasurement> Measurements,
    IReadOnlyList<SleepEntry> Sleep, IReadOnlyList<StepsEntry> Steps, IReadOnlyList<WaterEntry> Water,
    IReadOnlyList<(Habit Habit, HabitLog Log)> Habits);

public sealed record ExportCheckIn(CheckIn CheckIn, string FormName, IReadOnlyList<FormAnswer> Answers, IReadOnlyList<QuestionOption> Options);

/// <summary>Export reads. Every query runs under the tenant filters: a coach exports their own clients only.</summary>
public interface IExportRepository
{
    Task<IReadOnlyList<ExportClient>> ClientsAsync(CancellationToken cancellationToken);
    Task<(Client Client, ClientProfile? Profile, string CoachName)?> ClientAsync(Guid clientId, CancellationToken cancellationToken);
    Task<ExportProgress> ProgressAsync(Guid clientId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FoodLogEntry>> FoodLogAsync(Guid clientId, CancellationToken cancellationToken);
    Task<(IReadOnlyList<WorkoutSession> Sessions, IReadOnlyDictionary<Guid, string> ExerciseNames)> WorkoutsAsync(Guid clientId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ExportCheckIn>> CheckInsAsync(Guid clientId, CancellationToken cancellationToken);
    Task<IReadOnlyList<TestResult>> TestResultsAsync(Guid clientId, CancellationToken cancellationToken);

    /// <summary>Records the export in the audit trail (D2, §58): personal data left the platform.</summary>
    Task RecordAsync(string dataset, Guid? clientId, Guid? coachId, int rows, CancellationToken cancellationToken);
}

/// <summary>
/// Data export (§51): CSV per dataset. The coach exports their client list and, per client, client data, progress,
/// nutrition, workout history, check-ins and test results (one CSV or all in a ZIP); the Administrator exports
/// only the list of coaches (<c>ICoachAdministrationService</c>). Reports export as PDF (<c>ReportService</c>). Every export is
/// audited.
/// </summary>
public sealed class ExportService(IExportRepository repository, TimeProvider timeProvider)
{
    /// <summary>The coach's clients, with their computed status.</summary>
    public async Task<ExportFile> ClientListAsync(CancellationToken cancellationToken)
    {
        var today = Today();
        var clients = await repository.ClientsAsync(cancellationToken);
        var file = new ExportFile(Csv.Write(
            CsvHeaders.Localize(["Client ID", "Name", "Phone", "Email", "Join date", "Active", "Status", "Subscription", "Coach"]),
            clients.OrderBy(x => x.Client.Name).Select(x => (IReadOnlyList<object?>)[
                x.Client.Id, x.Client.Name, x.Client.Phone, x.Client.Email, x.Client.JoinDate, x.Client.IsActive,
                x.Client.GetStatus(today), x.Client.GetSubscriptionStatus(today), x.CoachName])),
            $"clients-{today:yyyy-MM-dd}.csv", "text/csv");
        await repository.RecordAsync("ClientList", null, null, clients.Count, cancellationToken);
        return file;
    }

    public async Task<ExportFile> ClientAsync(Guid clientId, ClientExport dataset, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(dataset)) throw new ValidationException(new Dictionary<string, string[]> { ["dataset"] = ["Unknown export."] });
        var found = await repository.ClientAsync(clientId, cancellationToken) ?? throw new NotFoundException("Client", clientId);
        var prefix = $"client-{found.Client.Id.ToString("N")[..8]}";
        var parts = dataset == ClientExport.All
            ? Enum.GetValues<ClientExport>().Where(x => x != ClientExport.All).ToArray()
            : [dataset];
        var files = new List<(string Name, byte[] Content, int Rows)>();
        foreach (var part in parts)
        {
            var (content, rows) = part switch
            {
                ClientExport.Client => ClientData(found.Client, found.Profile, found.CoachName),
                ClientExport.Progress => ProgressCsv(await repository.ProgressAsync(clientId, cancellationToken)),
                ClientExport.Nutrition => NutritionCsv(await repository.FoodLogAsync(clientId, cancellationToken)),
                ClientExport.Workouts => WorkoutsCsv(await repository.WorkoutsAsync(clientId, cancellationToken)),
                ClientExport.Tests => TestsCsv(await repository.TestResultsAsync(clientId, cancellationToken)),
                _ => CheckInsCsv(await repository.CheckInsAsync(clientId, cancellationToken))
            };
            files.Add(($"{prefix}-{part.ToString().ToLowerInvariant()}.csv", content, rows));
        }
        await repository.RecordAsync(dataset.ToString(), clientId, found.Client.CoachId, files.Sum(x => x.Rows), cancellationToken);
        if (dataset != ClientExport.All) return new ExportFile(files[0].Content, files[0].Name, "text/csv");

        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content, _) in files)
            {
                await using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                await entry.WriteAsync(content, cancellationToken);
            }
        }
        return new ExportFile(buffer.ToArray(), $"{prefix}-export-{Today():yyyy-MM-dd}.zip", "application/zip");
    }

    private static (byte[], int) ClientData(Client client, ClientProfile? profile, string coachName)
    {
        (string Field, object? Value)[] rows =
        [
            ("Client ID", client.Id), ("Name", client.Name), ("Phone", client.Phone), ("Email", client.Email),
            ("Join date", client.JoinDate), ("Active", client.IsActive), ("Coach", coachName),
            ("Date of birth", profile?.DateOfBirth), ("Sex", profile?.Sex), ("Height (cm)", profile?.HeightCm),
            ("Starting weight (kg)", profile?.StartingWeightKg), ("Starting body fat (%)", profile?.StartingBodyFatPercent),
            ("Goal", profile?.Goal), ("Activity level", profile?.ActivityLevel), ("Training days per week", profile?.TrainingDaysPerWeek),
            ("Average daily steps", profile?.AverageDailySteps), ("Training location", profile?.TrainingLocation),
            ("Training preferences", profile?.TrainingPreferences), ("Food preferences", profile?.FoodPreferences),
            ("Preferred foods", profile?.PreferredFoodsNote), ("Disliked foods", profile?.DislikedFoodsNote),
            ("Dietary restrictions", profile?.DietaryRestrictions), ("Dietary notes", profile?.DietaryNotes),
            ("Preferred meal count", profile?.PreferredMealCount), ("Bedtime", profile?.Bedtime), ("Wake time", profile?.WakeTime),
        ];
        return (Csv.Write(CsvHeaders.Localize(["Field", "Value"]), rows.Select(x => (IReadOnlyList<object?>)[CsvHeaders.Localize(x.Field), x.Value])), rows.Length);
    }

    private static (byte[], int) ProgressCsv(ExportProgress progress)
    {
        var rows = new List<(DateOnly Date, string Measure, object? Value, string Unit, EntrySource Source, string? Notes)>();
        rows.AddRange(progress.Weights.Select(x => (x.Date, "Weight", (object?)x.WeightKg, "kg", x.Source, x.Notes)));
        rows.AddRange(progress.BodyFat.Select(x => (x.Date, "Body fat", (object?)x.Percent, "%", x.Source, x.Notes)));
        rows.AddRange(progress.Measurements.Select(x => (x.Date, $"Measurement: {x.Site}", (object?)x.ValueCm, "cm", x.Source, x.Notes)));
        rows.AddRange(progress.Sleep.Select(x => (x.Date, "Sleep", (object?)x.Hours, "h", x.Source,
            x.Quality is { } quality ? $"Quality {quality}/5" + (x.Notes is null ? "" : " · " + x.Notes) : x.Notes)));
        rows.AddRange(progress.Steps.Select(x => (x.Date, "Steps", (object?)x.Steps, "steps", x.Source, x.Notes)));
        rows.AddRange(progress.Water.Select(x => (x.Date, "Water", (object?)x.AmountMl, "ml", x.Source, x.Notes)));
        // Habits for steps, water and sleep are the entries above (P32).
        rows.AddRange(progress.Habits.Select(x => (x.Log.Date, $"Habit: {x.Habit.Name}", (object?)x.Log.Value,
            x.Habit.Kind == HabitKind.CheckOff ? "done" : x.Habit.Unit ?? string.Empty, EntrySource.Manual, (string?)null)));
        return (Csv.Write(CsvHeaders.Localize(["Date", "Measure", "Value", "Unit", "Source", "Notes"]),
            rows.OrderBy(x => x.Date).ThenBy(x => x.Measure).Select(x => (IReadOnlyList<object?>)[x.Date, x.Measure, x.Value, x.Unit, x.Source, x.Notes])), rows.Count);
    }

    /// <summary>Test results with the test's name, unit and direction as recorded; values stay in the test's unit.</summary>
    private static (byte[], int) TestsCsv(IReadOnlyList<TestResult> results) =>
        (Csv.Write(CsvHeaders.Localize(["Date", "Test", "Kind", "Value", "Unit", "Higher is better", "Classification", "Classified by coach", "Recorded by", "Notes", "Recorded (UTC)"]),
            results.OrderBy(x => x.Date).ThenBy(x => x.NameEn).ThenBy(x => x.CreatedAt).Select(x => (IReadOnlyList<object?>)[
                x.Date, x.NameEn, x.Kind, x.Value, x.Unit, x.HigherIsBetter, x.Classification, x.IsClassificationOverridden, x.RecordedBy,
                x.Notes, x.CreatedAt])), results.Count);

    private static (byte[], int) NutritionCsv(IReadOnlyList<FoodLogEntry> entries) =>
        (Csv.Write(CsvHeaders.Localize(["Date", "Meal", "Food", "Quantity", "Unit", "Calories", "Protein (g)", "Carbohydrates (g)", "Fat (g)", "Fiber (g)", "Source", "Logged (UTC)"]),
            entries.OrderBy(x => x.Date).ThenBy(x => x.Slot).ThenBy(x => x.LoggedAt).Select(x => (IReadOnlyList<object?>)[
                x.Date, x.Slot, x.NameEn, x.Quantity ?? x.BaseAmount, x.UnitLabel, x.Calories, x.Protein, x.Carbohydrates, x.Fat, x.Fiber,
                x.Source, x.LoggedAt])), entries.Count);

    private static (byte[], int) WorkoutsCsv((IReadOnlyList<WorkoutSession> Sessions, IReadOnlyDictionary<Guid, string> ExerciseNames) data)
    {
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var session in data.Sessions.OrderBy(x => x.Date).ThenBy(x => x.StartedAt))
        {
            foreach (var exercise in session.Exercises.OrderBy(x => x.Order))
            {
                var name = data.ExerciseNames.GetValueOrDefault(exercise.ExerciseId, "Exercise");
                if (exercise.Sets.Count == 0)
                    rows.Add([session.Date, session.NameEn, session.Status, name, exercise.Block, exercise.IsSkipped, null, null, null, null, null, null, null, null, exercise.Notes]);
                foreach (var set in exercise.Sets.OrderBy(x => x.Order))
                    rows.Add([session.Date, session.NameEn, session.Status, name, exercise.Block, exercise.IsSkipped, set.Order + 1, set.Type, set.Status,
                        set.Reps, set.WeightKg, set.Rir, set.Rpe, set.DurationSeconds, set.Notes ?? exercise.Notes]);
            }
        }
        return (Csv.Write(CsvHeaders.Localize(["Date", "Workout", "Workout status", "Exercise", "Block", "Skipped", "Set", "Set type", "Set status", "Reps", "Weight (kg)", "RIR", "RPE", "Duration (s)", "Notes"]), rows), rows.Count);
    }

    private static (byte[], int) CheckInsCsv(IReadOnlyList<ExportCheckIn> checkIns)
    {
        var rows = new List<IReadOnlyList<object?>>();
        foreach (var item in checkIns.OrderBy(x => x.CheckIn.DueOn))
        {
            var checkIn = item.CheckIn;
            if (item.Answers.Count == 0) rows.Add([checkIn.DueOn, item.FormName, checkIn.SubmittedAt, checkIn.Status, checkIn.IsLate, null, null]);
            foreach (var answer in item.Answers)
                rows.Add([checkIn.DueOn, item.FormName, checkIn.SubmittedAt, checkIn.Status, checkIn.IsLate, answer.QuestionTextSnapshot,
                    ChoiceLabels.Of(answer.QuestionTypeSnapshot, answer.ValueJson, item.Options.Where(x => x.FormQuestionId == answer.FormQuestionId)) is { } labels
                        ? string.Join(", ", labels)
                        : AnswerText(answer.ValueJson, answer.MediaId is not null || answer.ExternalMediaUrl is not null)]);
        }
        // The coach's private notes are coaching notes, not the client's data, and are left out.
        return (Csv.Write(CsvHeaders.Localize(["Due", "Form", "Submitted (UTC)", "Status", "Late", "Question", "Answer"]), rows), rows.Count);
    }

    /// <summary>An answer as text: the value, the values of a list, Yes/No, or "File" for an upload.</summary>
    public static string AnswerText(string valueJson, bool isFile)
    {
        if (isFile) return "File";
        try
        {
            using var document = JsonDocument.Parse(valueJson);
            var value = document.RootElement;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString() ?? string.Empty,
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "Yes",
                JsonValueKind.False => "No",
                JsonValueKind.Array => string.Join(", ", value.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.GetRawText())),
                JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
                _ => value.GetRawText()
            };
        }
        catch (JsonException)
        {
            return valueJson;
        }
    }

    private DateOnly Today() => timeProvider.Today();
}
