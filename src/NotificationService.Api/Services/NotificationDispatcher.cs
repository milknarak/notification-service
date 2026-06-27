using NotificationService.Api.Domain;
using NotificationService.Api.Persistence;
using NotificationService.Api.Providers;

namespace NotificationService.Api.Services;

public class RetryOptions
{
    public int MaxAttempts { get; set; } = 3;

    public int BaseBackoffMs { get; set; } = 100;
}

public class NotificationDispatcher
{
    private readonly INotificationProviderResolver _resolver;
    private readonly RetryOptions _retry;
    private readonly ILogger<NotificationDispatcher> _logger;
    private readonly Func<DateTimeOffset> _clock;

    public NotificationDispatcher(
        INotificationProviderResolver resolver,
        RetryOptions retry,
        ILogger<NotificationDispatcher> logger,
        Func<DateTimeOffset>? clock = null)
    {
        _resolver = resolver;
        _retry = retry;
        _logger = logger;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task DispatchAsync(Notification notification, AppDbContext db, CancellationToken ct)
    {
        var provider = _resolver.Resolve(notification.Channel);
        var maxAttempts = Math.Max(1, _retry.MaxAttempts);
        ProviderSendResult? last = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            notification.RecordAttempt(_clock());

            try
            {
                last = await provider.SendAsync(notification, ct);
            }
            catch (Exception ex)
            {
                last = ProviderSendResult.TransientFailure($"Provider threw: {ex.Message}");
            }

            if (last.Success)
            {
                notification.MarkSent(_clock());
                await db.SaveChangesAsync(ct);
                _logger.LogInformation("Notification {Id} sent on attempt {Attempt}.", notification.Id, attempt);
                return;
            }

            if (!last.Transient)
            {
                notification.MarkFailed(last.Error ?? "Permanent failure", _clock());
                await db.SaveChangesAsync(ct);
                _logger.LogWarning("Notification {Id} permanently failed: {Reason}", notification.Id, last.Error);
                return;
            }

            if (attempt < maxAttempts && _retry.BaseBackoffMs > 0)
                await Task.Delay(_retry.BaseBackoffMs * attempt, ct);
        }

        var reason = $"Transient failure after {maxAttempts} attempts: {last?.Error}";
        notification.MarkFailed(reason, _clock());
        await db.SaveChangesAsync(ct);
        _logger.LogWarning("Notification {Id} failed: {Reason}", notification.Id, reason);
    }
}
