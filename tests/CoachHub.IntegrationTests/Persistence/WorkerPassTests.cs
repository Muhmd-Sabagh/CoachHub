using CoachHub.Infrastructure.Automations;
using CoachHub.Infrastructure.Clients;
using CoachHub.Infrastructure.Communications;
using CoachHub.Infrastructure.GroupMessages;
using CoachHub.Infrastructure.Notifications;
using CoachHub.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CoachHub.IntegrationTests.Persistence;

/// <summary>Background work runs in one process at a time while a host overlaps two of them.</summary>
public sealed class WorkerPassTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    private IServiceScopeFactory Scopes => factory.Services.GetRequiredService<IServiceScopeFactory>();

    [Fact]
    public async Task A_pass_is_skipped_while_another_process_runs_it_and_runs_again_afterwards()
    {
        var entered = new TaskCompletionSource();
        var finish = new TaskCompletionSource();
        var first = RunAsync("Mail", async () => { entered.SetResult(); await finish.Task; });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.False(await RunAsync("Mail", () => throw new InvalidOperationException("Ran twice.")));
        Assert.True(await RunAsync("Another worker", () => Task.CompletedTask));

        finish.SetResult();
        Assert.True(await first);
        Assert.True(await RunAsync("Mail", () => Task.CompletedTask));
    }

    [Fact]
    public async Task A_failed_pass_gives_the_lock_back()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync("Failing", () => throw new InvalidOperationException()));
        Assert.True(await RunAsync("Failing", () => Task.CompletedTask));
    }

    [Theory]
    [InlineData(typeof(AutomationWorker))]
    [InlineData(typeof(GroupMessageWorker))]
    [InlineData(typeof(NotificationDispatcher))]
    [InlineData(typeof(EventNotificationWorker))]
    [InlineData(typeof(SubscriptionScheduleWorker))]
    public async Task Every_background_worker_takes_its_lock(Type worker)
    {
        await using var other = await HoldAsync(worker.Name);
        var log = new CapturingLoggerFactory();
        var services = new ServiceCollection().AddSingleton<ILoggerFactory>(log)
            .AddSingleton(typeof(ILogger<>), typeof(Logger<>)).AddSingleton<GroupMessageSignal>().BuildServiceProvider();
        using var service = (BackgroundService)ActivatorUtilities.CreateInstance(services, worker, Scopes);

        await service.StartAsync(CancellationToken.None);
        var message = await log.First.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal($"{worker.Name} skipped a pass: another process is running it.", message);
    }

    [Fact]
    public void Every_hosted_worker_is_covered() =>
        Assert.Equal(
            [nameof(AutomationWorker), nameof(EventNotificationWorker), nameof(GroupMessageWorker), nameof(NotificationDispatcher), nameof(SubscriptionScheduleWorker)],
            factory.Services.GetServices<IHostedService>().OfType<BackgroundService>()
                .Where(x => x.GetType().Namespace!.StartsWith("CoachHub", StringComparison.Ordinal))
                .Select(x => x.GetType().Name).Order());

    private Task<bool> RunAsync(string worker, Func<Task> pass) =>
        WorkerPass.RunAsync(Scopes, worker, NullLogger.Instance, (_, _) => pass(), CancellationToken.None);

    /// <summary>The other process: a session of its own that holds the worker's lock.</summary>
    private async Task<SqlConnection> HoldAsync(string worker)
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(factory.Database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        // Waits, because the factory's own workers make a pass at start-up.
        command.CommandText = "DECLARE @r int; EXEC @r = sp_getapplock @Resource = @name, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 20000; SELECT @r;";
        command.Parameters.AddWithValue("@name", "Worker:" + worker);
        Assert.True((int)(await command.ExecuteScalarAsync())! >= 0);
        return connection;
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory, ILogger
    {
        public TaskCompletionSource<string> First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            First.TrySetResult(formatter(state, exception));
    }
}
