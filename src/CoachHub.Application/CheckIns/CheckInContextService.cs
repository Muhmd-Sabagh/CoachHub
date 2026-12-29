using CoachHub.Application.Adherence;
using CoachHub.Application.Assessments;
using CoachHub.Application.Common.Exceptions;
using CoachHub.Application.Progress;
using CoachHub.Domain.Progress;

namespace CoachHub.Application.CheckIns;

/// <summary>
/// What the coach compares a check-in with (P24): the weight trend, adherence since the previous check-in, and the
/// previous answers. On a client's first check-in only the weight points can have content.
/// </summary>
public sealed record CheckInContextResponse(
    Guid? PreviousCheckInId, DateOnly? PreviousCheckInOn, CheckInWeight Weight, AdherenceResponse? Adherence,
    IReadOnlyList<PreviousAnswer> PreviousAnswers);

/// <param name="ChangeSincePrevious">Kilograms gained or lost since the last weigh-in up to the previous check-in; null without one on either side.</param>
/// <param name="Points">The weigh-ins of the 8 weeks up to the check-in, oldest first.</param>
public sealed record CheckInWeight(decimal? ChangeSincePrevious, IReadOnlyList<SeriesPoint> Points);

/// <summary>The previous check-in's answer to a question, matched by the question's identity across form versions.</summary>
public sealed record PreviousAnswer(Guid QuestionStableKey, string ValueJson, Guid? MediaId, string? ExternalMediaUrl, IReadOnlyList<string>? ChoiceLabels = null);

/// <summary>
/// The context beside a check-in's answers (P24). Everything is as of the check-in, so an older one shows what the coach
/// would have seen then.
/// </summary>
public sealed class CheckInContextService(
    ICheckInRepository checkIns, IFormRepository forms, IProgressRepository progress, AdherenceService adherence)
{
    private const int TrendWeeks = 8;

    public async Task<CheckInContextResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var checkIn = await checkIns.FindAsync(id, false, cancellationToken) ?? throw new NotFoundException("Check-in", id);
        var previous = (await checkIns.ListForClientAsync(checkIn.ClientId, cancellationToken))
            .Where(x => x.DueOn < checkIn.DueOn).MaxBy(x => x.DueOn);
        var on = Day(checkIn.SubmittedAt);
        var weights = (await progress.ListAsync<WeightEntry>(checkIn.ClientId, null, on.AddDays(1), cancellationToken)).OrderBy(x => x.Date).ToArray();
        var points = Until(weights, checkIn.SubmittedAt).Where(x => x.Date > on.AddDays(-7 * TrendWeeks))
            .Select(x => new SeriesPoint(x.Date, x.WeightKg)).ToArray();
        if (previous is null) return new CheckInContextResponse(null, null, new CheckInWeight(null, points), null, []);

        var previousOn = Day(previous.SubmittedAt);
        var before = Until(weights, previous.SubmittedAt).LastOrDefault();
        var now = Until(weights, checkIn.SubmittedAt).LastOrDefault();
        // Without a weigh-in since the previous check-in nothing is known to have changed.
        var change = before is null || now is null || now.Date <= before.Date
            ? null
            : ProgressStatistics.Summarize([new(before.Date, before.WeightKg), new(now.Date, now.WeightKg)], before.Date, now.Date, 2).Change;

        // A previous check-in that was sent again after this one leaves no days between them.
        var from = previousOn.AddDays(1);
        var longest = on.AddDays(1 - ProgressService.MaximumRangeDays);
        var score = from > on ? null : await adherence.ScoreAsync(checkIn.ClientId, from < longest ? longest : from, on, cancellationToken);

        var current = (await forms.GetSubmissionAsync(checkIn.SubmissionId, cancellationToken))?.Answers.Select(x => x.QuestionStableKey).ToHashSet() ?? [];
        var answers = (await forms.GetSubmissionAsync(previous.SubmissionId, cancellationToken))?.Answers ?? [];
        return new CheckInContextResponse(previous.Id, previousOn, new CheckInWeight(change, points), score,
            answers.Where(x => current.Contains(x.QuestionStableKey))
                .Select(x => new PreviousAnswer(x.QuestionStableKey, x.ValueJson, x.MediaId, x.ExternalMediaUrl, x.ChoiceLabels)).ToArray());
    }

    /// <summary>
    /// The weigh-ins up to a check-in. The client's day can be one ahead of UTC, so the next day's counts when it was
    /// already there: a check-in sent just after midnight records its weight on that day.
    /// </summary>
    private static IEnumerable<WeightEntry> Until(IEnumerable<WeightEntry> weights, DateTimeOffset submittedAt) =>
        weights.Where(x => x.Date <= Day(submittedAt) || (x.Date == Day(submittedAt).AddDays(1) && x.CreatedAt <= submittedAt.AddMinutes(1)));

    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);
}
