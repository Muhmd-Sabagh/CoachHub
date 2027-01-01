using System.Net;
using CoachHub.Application.Communications;
using CoachHub.Infrastructure.Communications;

namespace CoachHub.IntegrationTests.Communications;

/// <summary>Email branding (§63): the brand frames the message, and no text can inject markup.</summary>
public sealed class BrandedEmailTests
{
    [Fact]
    public void The_brand_name_color_header_and_footer_frame_the_message()
    {
        var (html, text) = BrandedEmail.Render(new OutgoingMessage("client@example.test", "Your plan", "Line one\nLine two",
            new MessageBranding("Coach A Fitness", "Coach A Fitness", "#aa0000", "Hello from Coach A", "Coach A, Cairo")));

        Assert.Contains("Coach A Fitness", html);
        Assert.Contains("#aa0000", html);
        Assert.Contains("Hello from Coach A", html);
        Assert.Contains("Coach A, Cairo", html);
        Assert.Contains("Line one<br>Line two", html);
        Assert.Contains("Coach A Fitness", text);
        Assert.Contains("Line two", text);
    }

    [Fact]
    public void Brand_text_and_bodies_are_html_encoded_and_bad_colors_fall_back()
    {
        var (html, _) = BrandedEmail.Render(new OutgoingMessage("client@example.test", "<b>Subject</b>", "<script>alert(1)</script>",
            new MessageBranding("<img src=x onerror=alert(1)>", "Brand", "red;background:url(x)", null, null)));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("url(x)", html);
        Assert.Contains("#465fff", html);
    }

    [Fact]
    public void Web_addresses_are_links_and_cannot_break_out_of_them()
    {
        var html = Render("Set it here: https://app.example.test/reset-password?email=a%40b.test&token=x_Y-1.\nSee (http://example.test/help)، thanks");
        Assert.Contains("<a href=\"https://app.example.test/reset-password?email=a%40b.test&amp;token=x_Y-1\" dir=\"ltr\"", html);
        Assert.Contains(">https://app.example.test/reset-password?email=a%40b.test&amp;token=x_Y-1</a>.<br>See (<a href=\"http://example.test/help\"", html);
        Assert.Contains("http://example.test/help</a>)، thanks", WebUtility.HtmlDecode(html));

        var hostile = Render("javascript:alert(1) https://example.test/\"onclick=\"alert(1) https://example.test/<script>");
        Assert.DoesNotContain("href=\"javascript", hostile);
        Assert.DoesNotContain("\"onclick", hostile);
        Assert.DoesNotContain("<script", hostile);

        static string Render(string body) => BrandedEmail.Render(new OutgoingMessage("client@example.test", "Your plan", body,
            new MessageBranding("Coach A", "Coach A", "#aa0000", null, null))).Html;
    }

    [Fact]
    public void Each_text_is_laid_out_in_the_direction_of_its_language()
    {
        var arabic = Render("حدد كلمة المرور", "مرحبًا Ahmed،\nافتح هذا الرابط: https://app.example.test/reset-password?email=a%40b.test&token=" + new string('x', 200));
        Assert.Contains("<table role=\"presentation\" dir=\"rtl\"", arabic);
        Assert.Contains("<h1 dir=\"rtl\" align=\"right\"", arabic);
        Assert.Contains("<p dir=\"ltr\" align=\"left\" style=\"margin:0 0 16px;color:#475467\">Hello from Coach A", arabic);

        var english = Render("Your plan", "Hello أحمد, your new plan is ready.");
        Assert.Contains("<table role=\"presentation\" dir=\"ltr\"", english);
        Assert.DoesNotContain("rtl", english);

        static string Render(string subject, string body) => BrandedEmail.Render(new OutgoingMessage("client@example.test", subject, body,
            new MessageBranding("Coach A", "Coach A", "#aa0000", "Hello from Coach A", null))).Html;
    }
}
