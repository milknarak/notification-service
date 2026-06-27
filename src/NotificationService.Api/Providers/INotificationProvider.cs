using NotificationService.Api.Domain;

namespace NotificationService.Api.Providers;

/// <summary>Outcome of a single provider send attempt.</summary>
/// <param name="Success">True when the message was accepted by the provider.</param>
/// <param name="Error">Human-readable failure reason (null on success).</param>
/// <param name="Transient">
/// True when the failure is expected to be temporary (e.g. 503/timeout) and the
/// dispatcher may safely retry. Permanent failures (e.g. invalid recipient) set this false.
/// </param>
public record ProviderSendResult(bool Success, string? Error, bool Transient)
{
    public static ProviderSendResult Ok() => new(true, null, false);
    public static ProviderSendResult TransientFailure(string error) => new(false, error, true);
    public static ProviderSendResult PermanentFailure(string error) => new(false, error, false);
}

/// <summary>Abstraction over an external delivery channel (email, sms, ...).</summary>
public interface INotificationProvider
{
    NotificationChannel Channel { get; }

    Task<ProviderSendResult> SendAsync(Notification notification, CancellationToken ct);
}
