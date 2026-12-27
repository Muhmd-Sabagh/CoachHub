using System.Text.Json;
using CoachHub.API.Common.Errors;
using CoachHub.Application.Media;
using CoachHub.IntegrationTests.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoachHub.IntegrationTests.Security;

public sealed class GlobalExceptionHandlerTests(CoachHubApiFactory factory) : IClassFixture<CoachHubApiFactory>
{
    private readonly RecordingLogger _log = new();

    [Fact]
    public async Task A_caller_who_left_is_not_logged_as_an_error()
    {
        var error = await CancelledQueryAsync();

        Assert.Equal(StatusCodes.Status499ClientClosedRequest, (await HandleAsync(error, left: true)).Response.StatusCode);
        Assert.Equal(StatusCodes.Status499ClientClosedRequest,
            (await HandleAsync(new InvalidOperationException("A transient failure.", error), left: true)).Response.StatusCode);
        // What SqlClient throws when the caller leaves before the query is sent.
        Assert.Equal(StatusCodes.Status499ClientClosedRequest,
            (await HandleAsync(new InvalidOperationException("Operation cancelled by user."), left: true)).Response.StatusCode);
        Assert.DoesNotContain(_log.Levels, level => level >= LogLevel.Warning);
    }

    [Fact]
    public async Task Real_failures_are_still_logged_as_errors()
    {
        // The same SQL error while the caller is still waiting, and a bug that surfaced after the caller left.
        Assert.Equal(500, (await HandleAsync(await CancelledQueryAsync(), left: false)).Response.StatusCode);
        Assert.Equal(500, (await HandleAsync(new InvalidOperationException("A bug."), left: true)).Response.StatusCode);
        Assert.Equal(2, _log.Levels.Count(level => level == LogLevel.Error));
    }

    [Fact]
    public async Task A_missing_stored_file_answers_404_without_its_storage_key_and_is_logged()
    {
        var context = await HandleAsync(new StoredFileMissingException("2026/12/secret-key.png"), left: false);

        Assert.Equal(404, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var problem = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("The file is no longer available.", problem.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain("secret-key", problem.RootElement.GetRawText());
        Assert.Contains(LogLevel.Error, _log.Levels);
    }

    [Theory]
    [InlineData(true, 507, "The file could not be saved because there is no storage space left. Contact your coach or administrator.")]
    [InlineData(false, 500, "The file could not be saved. Try again.")]
    public async Task A_file_that_could_not_be_saved_is_explained_and_logged(bool full, int status, string message)
    {
        var context = await HandleAsync(new FileNotSavedException(full, new IOException("/private/media/x")), left: false);

        Assert.Equal(status, context.Response.StatusCode);
        context.Response.Body.Position = 0;
        using var problem = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(message, problem.RootElement.GetProperty("detail").GetString());
        Assert.DoesNotContain("private", problem.RootElement.GetRawText());
        Assert.Single(_log.Levels, LogLevel.Error);
    }

    private async Task<HttpContext> HandleAsync(Exception exception, bool left)
    {
        using var aborted = new CancellationTokenSource();
        if (left) await aborted.CancelAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = aborted.Token };
        context.Response.Body = new MemoryStream();
        var handler = new GlobalExceptionHandler(_log, scope.ServiceProvider.GetRequiredService<IProblemDetailsService>());
        Assert.True(await handler.TryHandleAsync(context, exception, CancellationToken.None));
        return context;
    }

    /// <summary>What SqlClient throws for a running query whose token is cancelled.</summary>
    private static async Task<Exception> CancelledQueryAsync()
    {
        var server = new Persistence.SqlServerTestDatabase().ConnectionString;
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(server) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "WAITFOR DELAY '00:00:20'";
        using var leave = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        return await Assert.ThrowsAnyAsync<Exception>(() => command.ExecuteNonQueryAsync(leave.Token));
    }

    private sealed class RecordingLogger : ILogger<GlobalExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }
}
