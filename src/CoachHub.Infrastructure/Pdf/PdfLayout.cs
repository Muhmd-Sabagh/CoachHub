using System.Globalization;
using System.Text.RegularExpressions;
using CoachHub.Application.Pdf;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;

namespace CoachHub.Infrastructure.Pdf;

/// <summary>Reading direction for every PDF: Arabic pages run right to left, so rows and columns are mirrored too.</summary>
internal static class PdfLayout
{
    public static void Direction(this PageDescriptor page, PlanPdfLanguage language)
    {
        if (language == PlanPdfLanguage.Arabic) page.ContentFromRightToLeft();
    }

    /// <summary>The far side of a row: right in English, left in Arabic.</summary>
    public static IContainer AlignEnd(this IContainer container, PlanPdfLanguage language) =>
        language == PlanPdfLanguage.Arabic ? container.AlignLeft() : container.AlignRight();

    /// <summary>
    /// Keeps a signed number, a fraction or a range in its written order inside Arabic text, which would otherwise show
    /// "-4.5" as "4.5-" and "8–12" as "12–8" (left-to-right marks).
    /// </summary>
    public static string Figure(string value, PlanPdfLanguage language) =>
        language == PlanPdfLanguage.Arabic && value.Length > 0 ? $"\u200E{value}\u200E" : value;

    public static TextBlockDescriptor DirectionAuto(this TextBlockDescriptor text, PlanPdfLanguage language) =>
        language == PlanPdfLanguage.Arabic ? text.DirectionFromRightToLeft() : text;
}

/// <summary>
/// A brand's primary colour as the PDFs use it: a fill with readable text on it, a light tint, and the colour as text on
/// white (darkened when the brand colour is too light to read).
/// </summary>
internal sealed partial record PdfColors(string Fill, string OnFill, string Tint, string TintBorder, string Text)
{
    private const double ReadableContrast = 4.5;

    public static PdfColors Of(string brandColor)
    {
        var fill = HexColor().IsMatch(brandColor) ? brandColor.ToUpperInvariant() : "#465FFF";
        var text = fill;
        while (Contrast(text, "#FFFFFF") < ReadableContrast) text = Mix(text, "#000000", 0.1);
        var onFill = Contrast(fill, "#FFFFFF") >= Contrast(fill, "#101828") ? "#FFFFFF" : "#101828";
        return new(fill, onFill, Mix(fill, "#FFFFFF", 0.9), Mix(fill, "#FFFFFF", 0.8), text);
    }

    private static string Mix(string color, string with, double share)
    {
        var (a, b) = (Channels(color), Channels(with));
        return "#" + string.Concat(a.Zip(b, (x, y) => ((int)Math.Floor(x + (y - x) * share)).ToString("X2", CultureInfo.InvariantCulture)));
    }

    /// <summary>The WCAG contrast ratio of two colours, 1 to 21.</summary>
    private static double Contrast(string first, string second)
    {
        var (a, b) = (Luminance(first), Luminance(second));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(string color)
    {
        var linear = Channels(color).Select(x => x / 255d).Select(x => x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4)).ToArray();
        return 0.2126 * linear[0] + 0.7152 * linear[1] + 0.0722 * linear[2];
    }

    private static int[] Channels(string color) =>
        [.. new[] { 1, 3, 5 }.Select(start => int.Parse(color.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture))];

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
