using CoachHub.Infrastructure.Auth;
using CoachHub.Infrastructure.Communications;

namespace CoachHub.API.Common.Hosting;

/// <summary>
/// Settings whose shipped value only works on a developer machine. Outside Development and Testing a wrong
/// password-reset address stops start-up, because every invitation and reset email would carry a dead or unsafe link.
/// Missing SMTP is logged as an error instead: the API still works, and the queued emails can be inspected.
/// </summary>
public static class DeploymentSettings
{
    public static void Enforce(IConfiguration configuration, IHostEnvironment environment, ILogger logger)
    {
        if (environment.IsDevelopment() || environment.IsEnvironment("Testing")) return;

        var resetUrl = configuration.GetSection(AuthExperienceOptions.SectionName).Get<AuthExperienceOptions>()?.PasswordResetUrl;
        if (ResetUrlProblem(resetUrl) is { } problem)
            throw new InvalidOperationException(
                $"{AuthExperienceOptions.SectionName}:{nameof(AuthExperienceOptions.PasswordResetUrl)} {problem} " +
                "Set it to the web app's reset page, such as https://app.your-domain.com/reset-password.");

        var mail = configuration.GetSection(CommunicationOptions.SectionName).Get<CommunicationOptions>();
        if (string.IsNullOrWhiteSpace(mail?.SmtpHost) || string.IsNullOrWhiteSpace(mail.FromEmail))
            logger.LogError(
                "SMTP is not configured (Communications:SmtpHost and Communications:FromEmail). Client invitations, " +
                "password resets and email notifications will not be delivered.");
    }

    /// <summary>What is wrong with the address, or null when it can be used in emails.</summary>
    public static string? ResetUrlProblem(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "is missing.";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url)) return "is not a full address.";
        if (url.Scheme != Uri.UriSchemeHttps) return "must use HTTPS.";
        if (url.IsLoopback) return "points to the local machine.";
        // Reserved for documentation (RFC 2606); the shipped placeholder uses it.
        if (url.Host.EndsWith(".example", StringComparison.OrdinalIgnoreCase)) return "still has the placeholder address.";
        // The emailed link adds its own query string to this address.
        if (url.Query.Length > 0 || url.Fragment.Length > 0) return "must not have a query string or a fragment.";
        return null;
    }
}
