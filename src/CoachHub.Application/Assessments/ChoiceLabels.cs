using System.Text.Json;
using CoachHub.Domain.Assessments;

namespace CoachHub.Application.Assessments;

/// <summary>
/// The labels of a choice answer. An answer stores the options' values, which the client never sees; whoever reads it
/// must see what the client picked.
/// </summary>
public static class ChoiceLabels
{
    /// <summary>The picked options' labels, in the stored order; null when the question is not a choice.</summary>
    public static IReadOnlyList<string>? Of(QuestionType type, string valueJson, IEnumerable<QuestionOption> options)
    {
        if (type is not (QuestionType.SingleChoice or QuestionType.MultipleChoice)) return null;
        var values = type == QuestionType.SingleChoice
            ? [JsonSerializer.Deserialize<string>(valueJson)!]
            : JsonSerializer.Deserialize<string[]>(valueJson)!;
        var labels = options.ToDictionary(x => x.Value, x => x.Label);
        return values.Select(x => labels.GetValueOrDefault(x, x)).ToArray();
    }
}
