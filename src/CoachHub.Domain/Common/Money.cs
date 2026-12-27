namespace CoachHub.Domain.Common;

/// <summary>Amounts are stored with two decimals, so a finer one would be rounded and the books would not add up.</summary>
public static class Money
{
    public const decimal Maximum = 1_000_000m;

    public static bool HasCents(decimal amount) => decimal.Round(amount, 2) == amount;

    /// <summary>A positive amount in whole cents, up to <see cref="Maximum"/>.</summary>
    public static decimal Required(decimal amount, string name)
    {
        if (amount is <= 0 or > Maximum) throw new ArgumentOutOfRangeException(name, "Enter an amount between 0.01 and 1000000.");
        if (!HasCents(amount)) throw new ArgumentOutOfRangeException(name, "Enter an amount with at most 2 decimals.");
        return amount;
    }
}
