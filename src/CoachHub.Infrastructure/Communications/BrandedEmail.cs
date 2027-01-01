using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CoachHub.Application.Communications;

namespace CoachHub.Infrastructure.Communications;

/// <summary>
/// Renders a message in its brand's email layout (§63 email branding): the brand name in its
/// primary color, the brand's header and footer, and the body. Web addresses become links. Every value is
/// HTML-encoded, so brand text and message bodies cannot inject markup. An Arabic message is laid out right to left, and each
/// text in its own direction, because a brand's header may be in the other language.
/// </summary>
public static partial class BrandedEmail
{
    public static (string Html, string Text) Render(OutgoingMessage message)
    {
        var brand = message.Branding;
        var color = IsHexColor(brand.PrimaryColor) ? brand.PrimaryColor : "#465fff";
        var whole = message.Subject + "\n" + message.Body;

        var html = new StringBuilder()
            .Append("<!doctype html><html><body style=\"margin:0;padding:24px;background:#f9fafb;font-family:Arial,Helvetica,sans-serif;color:#101828\">")
            .Append("<table role=\"presentation\" dir=\"").Append(IsArabic(whole) ? "rtl" : "ltr").Append("\" width=\"100%\" style=\"max-width:600px;margin:0 auto;background:#ffffff;border-radius:8px;border-top:4px solid ")
            .Append(color).Append("\"><tr><td style=\"padding:24px\">")
            .Append("<p").Append(Direction(whole)).Append(" style=\"margin:0 0 16px;font-size:20px;font-weight:bold;color:").Append(color).Append("\">")
            .Append(Encode(brand.BrandName)).Append("</p>");
        if (!string.IsNullOrWhiteSpace(brand.EmailHeader))
            html.Append("<p").Append(Direction(brand.EmailHeader)).Append(" style=\"margin:0 0 16px;color:#475467\">").Append(Paragraphs(brand.EmailHeader)).Append("</p>");
        html.Append("<h1").Append(Direction(message.Subject)).Append(" style=\"margin:0 0 12px;font-size:18px\">").Append(Encode(message.Subject)).Append("</h1>")
            .Append("<p").Append(Direction(message.Body)).Append(" style=\"margin:0 0 16px;line-height:1.5\">").Append(Paragraphs(message.Body)).Append("</p>");
        if (!string.IsNullOrWhiteSpace(brand.EmailFooter))
            html.Append("<p").Append(Direction(brand.EmailFooter)).Append(" style=\"margin:24px 0 0;font-size:12px;color:#667085\">").Append(Paragraphs(brand.EmailFooter)).Append("</p>");
        html.Append("</td></tr></table></body></html>");

        var text = new StringBuilder().AppendLine(brand.BrandName).AppendLine();
        if (!string.IsNullOrWhiteSpace(brand.EmailHeader)) text.AppendLine(brand.EmailHeader).AppendLine();
        text.AppendLine(message.Body);
        if (!string.IsNullOrWhiteSpace(brand.EmailFooter)) text.AppendLine().AppendLine("--").AppendLine(brand.EmailFooter);
        return (html.ToString(), text.ToString());
    }

    /// <summary>
    /// Written on every text with its alignment, because mail programs drop the attributes of the page and some
    /// ignore <c>dir="auto"</c>.
    /// </summary>
    private static string Direction(string value) => IsArabic(value) ? " dir=\"rtl\" align=\"right\"" : " dir=\"ltr\" align=\"left\"";

    /// <summary>Whether most letters are Arabic, links left out: an English message may name an Arabic client, and the other way round.</summary>
    private static bool IsArabic(string value)
    {
        var letters = value.Split([' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word => !word.Contains("://", StringComparison.Ordinal)).SelectMany(word => word).Where(char.IsLetter).ToArray();
        return letters.Count(letter => letter is >= '\u0600' and <= '\u06FF') * 2 > letters.Length;
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string Paragraphs(string value)
    {
        var text = value.Replace("\r\n", "\n", StringComparison.Ordinal);
        var html = new StringBuilder();
        var written = 0;
        foreach (Match link in WebAddress().Matches(text))
        {
            var address = Encode(link.Value);
            html.Append(Lines(text[written..link.Index]))
                .Append("<a href=\"").Append(address).Append("\" dir=\"ltr\" style=\"color:#175cd3;word-break:break-all\">").Append(address).Append("</a>");
            written = link.Index + link.Length;
        }
        return html.Append(Lines(text[written..])).ToString();

        static string Lines(string part) => Encode(part).Replace("\n", "<br>", StringComparison.Ordinal);
    }

    /// <summary>A web address in a text, without the punctuation that ends the sentence around it.</summary>
    [GeneratedRegex("""https?://[^\s<>"']*[^\s<>"'.,;:!?()،؛؟]""", RegexOptions.IgnoreCase)]
    private static partial Regex WebAddress();

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}
