using CoachHub.Application.Communications;
using CoachHub.Domain.Communications;
using CoachHub.Infrastructure.Persistence;
using CoachHub.IntegrationTests.Auth;
using CoachHub.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoachHub.IntegrationTests.Communications;

/// <summary>The outbox keeps a message until it is sent: across restarts, provider timeouts and outages.</summary>
public sealed class NotificationDispatchTests(CoachHubApiFactory factory) : IClassFixture<CoachHubApiFactory>
{
    private readonly DispatchHarness _outbox = new(factory);

    [Fact]
    public async Task An_attempt_cut_short_by_a_crash_is_retried_after_its_lease()
    {
        await _outbox.CrashWhileSendingAsync();

        // Another pass must not send it a second time while the first attempt may still be running.
        await _outbox.DispatchAsync(_outbox.Deliver);
        Assert.Equal(0, _outbox.Delivered);

        _outbox.Advance(Notification.AttemptLease);
        await _outbox.DispatchAsync(_outbox.Deliver);
        Assert.Equal(1, _outbox.Delivered);
        var item = await _outbox.ReadAsync();
        Assert.Equal((NotificationStatus.Sent, 2, (DateTimeOffset?)null), (item.Status, item.AttemptCount, item.NextAttemptAt));
    }

    [Fact]
    public async Task A_shutdown_during_a_send_plans_a_retry_and_stops()
    {
        await _outbox.ScheduleAsync();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _outbox.DispatchAsync(() =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        }, stop.Token));
        Assert.Equal(NotificationStatus.Failed, (await _outbox.ReadAsync()).Status);

        _outbox.Advance(TimeSpan.FromMinutes(1));
        await _outbox.DispatchAsync(_outbox.Deliver);
        Assert.Equal(1, _outbox.Delivered);
    }

    [Fact]
    public async Task A_message_sent_just_before_a_shutdown_is_not_sent_again()
    {
        await _outbox.ScheduleAsync();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _outbox.DispatchAsync(() =>
        {
            stop.Cancel();
            return _outbox.Deliver();
        }, stop.Token));

        _outbox.Advance(TimeSpan.FromDays(1));
        await _outbox.DispatchAsync(_outbox.Deliver);
        Assert.Equal(1, _outbox.Delivered);
    }

    [Fact]
    public async Task A_provider_timeout_is_a_failed_attempt_and_does_not_end_the_pass()
    {
        await _outbox.ScheduleAsync();
        await _outbox.DispatchAsync(() => throw new TaskCanceledException("The request timed out."));

        var item = await _outbox.ReadAsync();
        Assert.Equal((NotificationStatus.Failed, "The provider did not answer in time."), (item.Status, item.LastError));
        Assert.Equal(_outbox.Now.AddMinutes(1), item.NextAttemptAt);
    }

    [Fact]
    public async Task A_message_outlives_an_overnight_outage()
    {
        await _outbox.ScheduleAsync();
        var recovered = _outbox.Now.AddHours(12);
        for (var minutes = 0; minutes < 14 * 60; minutes += 5)
        {
            await _outbox.DispatchAsync(() => _outbox.Now < recovered ? throw new InvalidOperationException("Down") : _outbox.Deliver());
            _outbox.Advance(TimeSpan.FromMinutes(5));
        }
        Assert.Equal(1, _outbox.Delivered);
    }

    [Fact]
    public async Task Retries_end_even_when_the_last_attempt_is_interrupted()
    {
        await _outbox.ScheduleAsync();
        for (var attempt = 1; attempt < Notification.MaximumAttempts; attempt++)
        {
            await _outbox.DispatchAsync(() => throw new InvalidOperationException("Down"));
            _outbox.Advance(TimeSpan.FromHours(6));
        }
        await _outbox.StartOnlyAsync();
        _outbox.Advance(TimeSpan.FromDays(1));

        await _outbox.DispatchAsync(_outbox.Deliver);
        await _outbox.DispatchAsync(_outbox.Deliver);
        var item = await _outbox.ReadAsync();
        Assert.Equal((NotificationStatus.Failed, Notification.MaximumAttempts, (DateTimeOffset?)null), (item.Status, item.AttemptCount, item.NextAttemptAt));
        Assert.Equal(0, _outbox.Delivered);
    }
}

/// <summary>The same recovery on SQL Server, which proves the due query and the migrated column.</summary>
public sealed class NotificationDispatchSqlTests(CoachHubSqlApiFactory factory) : IClassFixture<CoachHubSqlApiFactory>
{
    [Fact]
    public async Task Interrupted_and_failed_messages_are_picked_up_when_due()
    {
        var outbox = new DispatchHarness(factory);
        await outbox.CrashWhileSendingAsync();
        await outbox.DispatchAsync(outbox.Deliver);
        Assert.Equal(0, outbox.Delivered);

        outbox.Advance(Notification.AttemptLease);
        await outbox.DispatchAsync(() => throw new InvalidOperationException("Down"));
        await outbox.DispatchAsync(outbox.Deliver);
        Assert.Equal(0, outbox.Delivered);

        outbox.Advance(TimeSpan.FromMinutes(5));
        await outbox.DispatchAsync(outbox.Deliver);
        Assert.Equal(1, outbox.Delivered);
    }
}

/// <summary>
/// One message sent through <see cref="NotificationService"/> with a manual clock and a scripted provider. The clock
/// starts far in the future, so the host's own dispatcher never sees the message.
/// </summary>
internal sealed class DispatchHarness(WebApplicationFactory<Program> factory)
{
    private readonly ManualClock _clock = new();
    private readonly string _recipient = $"{Guid.NewGuid():N}@example.com";

    public int Delivered { get; private set; }
    public DateTimeOffset Now => _clock.Now;
    public void Advance(TimeSpan by) => _clock.Now += by;
    public Task Deliver() { Delivered++; return Task.CompletedTask; }

    public Task ScheduleAsync() => WithDatabaseAsync(async db =>
    {
        db.Add(Notification.Schedule(null, null, NotificationChannel.Email, _recipient, "Password reset", "Link", Now, isAccountMessage: true));
        await db.SaveChangesAsync();
    });

    /// <summary>The process died after the attempt was recorded and before its outcome was.</summary>
    public async Task CrashWhileSendingAsync()
    {
        await ScheduleAsync();
        await StartOnlyAsync();
    }

    public Task StartOnlyAsync() => WithDatabaseAsync(async db =>
    {
        (await db.Set<Notification>().SingleAsync(x => x.Recipient == _recipient)).Start(Now);
        await db.SaveChangesAsync();
    });

    public async Task<Notification> ReadAsync()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<CoachHubDbContext>().Set<Notification>().AsNoTracking()
            .SingleAsync(x => x.Recipient == _recipient);
    }

    public async Task DispatchAsync(Func<Task> send, CancellationToken token = default)
    {
        using var scope = factory.Services.CreateScope();
        IEnumerable<INotificationSender> senders = [new ScriptedSender(message => message.Recipient == _recipient ? send() : Task.CompletedTask)];
        await ActivatorUtilities.CreateInstance<NotificationService>(scope.ServiceProvider, senders, _clock).DispatchDueAsync(token);
    }

    private async Task WithDatabaseAsync(Func<CoachHubDbContext, Task> work)
    {
        using var scope = factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<CoachHubDbContext>());
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2040, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class ScriptedSender(Func<OutgoingMessage, Task> send) : INotificationSender
    {
        public NotificationChannel Channel => NotificationChannel.Email;
        public Task SendAsync(OutgoingMessage message, CancellationToken token) => send(message);
    }
}
