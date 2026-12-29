namespace CoachHub.IntegrationTests.ReferenceData;

/// <summary>Unique three-letter currency codes: XAA, XAB … Real currencies never clash with them in a test's text.</summary>
internal static class TestCurrencies
{
    private static int _last = -1;

    public static string NextCode()
    {
        var number = Interlocked.Increment(ref _last) % (26 * 26);
        return string.Concat("X", (char)('A' + number / 26), (char)('A' + number % 26));
    }
}
