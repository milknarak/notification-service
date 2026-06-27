using Microsoft.Extensions.Logging.Abstractions;
using NotificationService.Api.Domain;
using NotificationService.Api.Providers;
using NotificationService.Api.Services;
using Xunit;

namespace NotificationService.Tests;

public class DispatcherTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly RetryOptions FastRetry = new() { MaxAttempts = 3, BaseBackoffMs = 0 };

    private static NotificationDispatcher BuildDispatcher(params INotificationProvider[] providers)
    {
        var resolver = new NotificationProviderResolver(providers);
        return new NotificationDispatcher(resolver, FastRetry, NullLogger<NotificationDispatcher>.Instance, () => T0);
    }

    private static Notification Queue(TestDb db, NotificationChannel channel = NotificationChannel.Email)
    {
        var n = Notification.CreateQueued("a@b.com", channel, "hi", T0);
        db.Context.Notifications.Add(n);
        db.Context.SaveChanges();
        return n;
    }

    [Fact]
    public async Task SuccessOnFirstTry_MarksSent_OneAttempt()
    {
        using var db = new TestDb();
        var provider = new ScriptedProvider(NotificationChannel.Email, ProviderSendResult.Ok());
        var dispatcher = BuildDispatcher(provider);
        var n = Queue(db);

        await dispatcher.DispatchAsync(n, db.Context, CancellationToken.None);

        Assert.Equal(NotificationStatus.Sent, n.Status);
        Assert.Equal(1, n.Attempts);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task TransientThenSuccess_Retries_ThenMarksSent()
    {
        using var db = new TestDb();
        var provider = new ScriptedProvider(
            NotificationChannel.Email,
            ProviderSendResult.TransientFailure("503"),
            ProviderSendResult.Ok());
        var dispatcher = BuildDispatcher(provider);
        var n = Queue(db);

        await dispatcher.DispatchAsync(n, db.Context, CancellationToken.None);

        Assert.Equal(NotificationStatus.Sent, n.Status);
        Assert.Equal(2, n.Attempts);
    }

    [Fact]
    public async Task AlwaysTransient_FailsAfterMaxAttempts()
    {
        using var db = new TestDb();
        var provider = new ScriptedProvider(NotificationChannel.Email, ProviderSendResult.TransientFailure("503"));
        var dispatcher = BuildDispatcher(provider);
        var n = Queue(db);

        await dispatcher.DispatchAsync(n, db.Context, CancellationToken.None);

        Assert.Equal(NotificationStatus.Failed, n.Status);
        Assert.Equal(FastRetry.MaxAttempts, n.Attempts);
        Assert.Contains("after 3 attempts", n.FailureReason);
    }

    [Fact]
    public async Task PermanentFailure_NotRetried()
    {
        using var db = new TestDb();
        var provider = new ScriptedProvider(NotificationChannel.Email, ProviderSendResult.PermanentFailure("invalid recipient"));
        var dispatcher = BuildDispatcher(provider);
        var n = Queue(db);

        await dispatcher.DispatchAsync(n, db.Context, CancellationToken.None);

        Assert.Equal(NotificationStatus.Failed, n.Status);
        Assert.Equal(1, n.Attempts);
        Assert.Equal("invalid recipient", n.FailureReason);
    }

    [Fact]
    public async Task TerminalStateIsPersisted()
    {
        using var db = new TestDb();
        var provider = new ScriptedProvider(NotificationChannel.Email, ProviderSendResult.Ok());
        var dispatcher = BuildDispatcher(provider);
        var n = Queue(db);

        await dispatcher.DispatchAsync(n, db.Context, CancellationToken.None);

        var reloaded = await db.Context.Notifications.FindAsync(n.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(NotificationStatus.Sent, reloaded!.Status);
    }
}
