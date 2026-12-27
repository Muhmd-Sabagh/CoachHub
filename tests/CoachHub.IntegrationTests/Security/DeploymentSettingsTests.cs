using CoachHub.API.Common.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CoachHub.IntegrationTests.Security;

/// <summary>Settings that would send dead links or lose emails: a wrong reset address stops start-up, missing SMTP is reported.</summary>
public sealed class DeploymentSettingsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/reset-password")]
    [InlineData("https://coachhub.example/reset-password")]
    [InlineData("http://app.coachhub.test/reset-password")]
    [InlineData("https://localhost:65194/reset-password")]
    [InlineData("https://app.coachhub.test/reset-password?lang=ar")]
    public void A_wrong_reset_address_stops_startup_except_in_development(string? url)
    {
        var configuration = Configuration(url);
        var error = Assert.Throws<InvalidOperationException>(() =>
            DeploymentSettings.Enforce(configuration, Environment("Production"), NullLogger.Instance));
        Assert.Contains("Authentication:Experience:PasswordResetUrl", error.Message);
        Assert.Throws<InvalidOperationException>(() =>
            DeploymentSettings.Enforce(configuration, Environment("Staging"), NullLogger.Instance));
        DeploymentSettings.Enforce(configuration, Environment("Development"), NullLogger.Instance);
        DeploymentSettings.Enforce(configuration, Environment("Testing"), NullLogger.Instance);
    }

    [Theory]
    [InlineData("", "", 1)]
    [InlineData("smtp.coachhub.test", "", 1)]
    [InlineData("smtp.coachhub.test", "hello@coachhub.test", 0)]
    public void Missing_mail_settings_are_reported_but_do_not_stop_startup(string host, string from, int errors)
    {
        var logger = new ErrorCounter();
        DeploymentSettings.Enforce(Configuration("https://app.coachhub.test/reset-password", host, from), Environment("Production"), logger);
        Assert.Equal(errors, logger.Errors);
    }

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name };

    private static IConfiguration Configuration(string? url, string host = "", string from = "") =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Experience:PasswordResetUrl"] = url,
            ["Communications:SmtpHost"] = host,
            ["Communications:FromEmail"] = from
        }).Build();

    private sealed class ErrorCounter : ILogger
    {
        public int Errors { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error) Errors++;
        }
    }
}
