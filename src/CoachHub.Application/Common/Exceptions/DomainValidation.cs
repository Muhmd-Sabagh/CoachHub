namespace CoachHub.Application.Common.Exceptions;

/// <summary>
/// Runs domain code and turns its <see cref="ArgumentException"/> invariants into a field-keyed
/// <see cref="ValidationException"/> (400) named after the offending parameter.
/// </summary>
public static class DomainValidation
{
    public static void Run(Action action, string fallbackField)
    {
        try
        {
            action();
        }
        catch (ArgumentException exception)
        {
            throw ToValidation(exception, fallbackField);
        }
    }

    public static T Run<T>(Func<T> action, string fallbackField)
    {
        try
        {
            return action();
        }
        catch (ArgumentException exception)
        {
            throw ToValidation(exception, fallbackField);
        }
    }

    private static ValidationException ToValidation(ArgumentException exception, string fallbackField)
    {
        var field = string.IsNullOrWhiteSpace(exception.ParamName) ? fallbackField : exception.ParamName;
        field = char.ToLowerInvariant(field[0]) + field[1..];
        return new ValidationException(new Dictionary<string, string[]> { [field] = [MessageOf(exception)] });
    }

    /// <summary>
    /// The message for people: .NET adds the parameter's name and the refused value after it, which would also keep the
    /// message catalog from finding its translation.
    /// </summary>
    public static string MessageOf(ArgumentException exception)
    {
        var suffix = exception.ParamName is null ? -1
            : exception.Message.IndexOf($" (Parameter '{exception.ParamName}')", StringComparison.Ordinal);
        var message = suffix < 0 ? exception.Message : exception.Message[..suffix];
        return exception is ArgumentOutOfRangeException && message.StartsWith("Specified argument", StringComparison.Ordinal)
            ? "The value is out of range."
            : message;
    }
}
