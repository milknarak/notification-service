using NotificationService.Api.Domain;

namespace NotificationService.Api.Providers;

/// <summary>
/// Tunable behaviour of the fake provider. Rates are probabilities in [0, 1].
/// Set <see cref="Seed"/> for deterministic behaviour (used by tests).
/// </summary>
public class FakeProviderOptions
{
    /// <summary>Always-applied base latency to mimic a network round-trip.</summary>
    public int BaseDelayMs { get; set; } = 20;

    /// <summary>Probability that this send is "slow" and incurs an extra delay.</summary>
    public double SlowRate { get; set; } = 0.20;

    /// <summary>Extra delay added when a send is slow</summary>
    public int SlowDelayMs { get; set; } = 800;

    /// <summary>Probability of a temporary failure (503/timeout) that may be retried. ⚠️</summary>
    public double TransientFailureRate { get; set; } = 0.30;

    /// <summary>Probability of a permanent failure (not retried).</summary>
    public double PermanentFailureRate { get; set; } = 0.05;

    /// <summary>Optional fixed seed for reproducible runs/tests. Null = time-based.</summary>
    public int? Seed { get; set; }
}

public sealed class FakeNotificationProvider : INotificationProvider
{
    private readonly FakeProviderOptions _options;
    private readonly Random _random;
    private readonly object _lock = new();

    public FakeNotificationProvider(NotificationChannel channel, FakeProviderOptions options)
    {
        Channel = channel;
        _options = options;
        _random = options.Seed is int seed ? new Random(seed) : new Random();
    }

    public NotificationChannel Channel { get; }

    public async Task<ProviderSendResult> SendAsync(Notification notification, CancellationToken ct)
    {
        double slowRoll, permRoll, transientRoll;
        lock (_lock)
        {
            slowRoll = _random.NextDouble();
            permRoll = _random.NextDouble();
            transientRoll = _random.NextDouble();
        }

        var delay = _options.BaseDelayMs;
        if (slowRoll < _options.SlowRate)
            delay += _options.SlowDelayMs;
        if (delay > 0)
            await Task.Delay(delay, ct);

        if (permRoll < _options.PermanentFailureRate)
            return ProviderSendResult.PermanentFailure(
                $"{Channel} provider rejected message for '{notification.Recipient}' (invalid recipient).");

        if (transientRoll < _options.TransientFailureRate)
            return ProviderSendResult.TransientFailure(
                $"{Channel} provider temporarily unavailable (503/timeout).");

        return ProviderSendResult.Ok();
    }
}

public interface INotificationProviderResolver
{
    INotificationProvider Resolve(NotificationChannel channel);
}

public sealed class NotificationProviderResolver : INotificationProviderResolver
{
    private readonly IReadOnlyDictionary<NotificationChannel, INotificationProvider> _providers;

    public NotificationProviderResolver(IEnumerable<INotificationProvider> providers)
    {
        _providers = providers.ToDictionary(p => p.Channel);
    }

    public INotificationProvider Resolve(NotificationChannel channel)
    {
        if (_providers.TryGetValue(channel, out var provider))
            return provider;
        throw new NotSupportedException($"No provider registered for channel '{channel}'.");
    }
}
