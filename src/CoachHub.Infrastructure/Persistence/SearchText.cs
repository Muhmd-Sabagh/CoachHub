using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace CoachHub.Infrastructure.Persistence;

/// <summary>
/// Makes Arabic spellings that people mix up equal in a search: every alef is ا, ى is ي, ة is ه, and diacritics and the
/// tatweel don't count. Fold both the stored text and the typed one. The web client's pickers use the same rules.
/// </summary>
public static class SearchText
{
    private const char Tatweel = '\u0640';

    /// <summary>Alef with hamza above, hamza below, madda and wasla; alef maksura; ta marbuta; the eight diacritics and the superscript alef.</summary>
    private const string From = "\u0623\u0625\u0622\u0671\u0649\u0629\u064B\u064C\u064D\u064E\u064F\u0650\u0651\u0652\u0670";

    /// <summary>What each character of <see cref="From"/> becomes; a tatweel is removed afterwards.</summary>
    private const string To = "\u0627\u0627\u0627\u0627\u064A\u0647\u0640\u0640\u0640\u0640\u0640\u0640\u0640\u0640\u0640";

    /// <summary>Runs in SQL inside a query, and here for the typed text.</summary>
    public static string Fold(string text) => string.Concat(text
        .Select(character => From.IndexOf(character, StringComparison.Ordinal) is >= 0 and var index ? To[index] : character)
        .Where(character => character != Tatweel));

    internal static void Map(ModelBuilder modelBuilder) =>
        modelBuilder.HasDbFunction(typeof(SearchText).GetMethod(nameof(Fold), BindingFlags.Public | BindingFlags.Static)!)
            .HasTranslation(arguments =>
            {
                var text = arguments[0];
                SqlExpression Constant(string value) => new SqlConstantExpression(value, text.TypeMapping);
                SqlExpression Call(string name, params SqlExpression[] values) =>
                    new SqlFunctionExpression(name, values, true, values.Select(_ => true), typeof(string), text.TypeMapping);
                // A binary collation compares the characters themselves; others treat the diacritics as nothing.
                var binary = new CollateExpression(text, "Latin1_General_100_BIN2");
                var folded = Call("REPLACE", Call("TRANSLATE", binary, Constant(From), Constant(To)), Constant(Tatweel.ToString()), Constant(string.Empty));
                return new CollateExpression(folded, "DATABASE_DEFAULT");
            });
}
