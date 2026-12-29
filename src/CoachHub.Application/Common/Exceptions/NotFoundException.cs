namespace CoachHub.Application.Common.Exceptions;

/// <summary>The message names the kind of record only: its identifier means nothing to the person who reads it.</summary>
public sealed class NotFoundException(string resourceName, object resourceKey)
    : ApplicationExceptionBase($"{resourceName} was not found.")
{
    public object ResourceKey { get; } = resourceKey;
}
