namespace NotificationService.Api.Domain;

public class Notification
{
    public Guid Id { get; private set; }
    public string Recipient { get; private set; } = default!;
    public NotificationChannel Channel { get; private set; }
    public string Message { get; private set; } = default!;
    public NotificationStatus Status { get; private set; }
    public string? FailureReason { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    private Notification() { }

    private Notification(Guid id, string recipient, NotificationChannel channel, string message, DateTimeOffset now)
    {
        Id = id;
        Recipient = recipient;
        Channel = channel;
        Message = message;
        Status = NotificationStatus.Queued;
        Attempts = 0;
        CreatedAt = now;
        UpdatedAt = now;
    }

    /// <summary>Create a new notification in the <see cref="NotificationStatus.Queued"/> state.</summary>
    public static Notification CreateQueued(string recipient, NotificationChannel channel, string message, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(recipient))
            throw new ArgumentException("Recipient is required.", nameof(recipient));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("Message is required.", nameof(message));

        return new Notification(Guid.NewGuid(), recipient.Trim(), channel, message, now);
    }

    /// <summary>Record that a delivery attempt was made (whether it succeeded or not).</summary>
    public void RecordAttempt(DateTimeOffset now)
    {
        EnsureNotTerminal();
        Attempts++;
        UpdatedAt = now;
    }

    /// <summary>Transition Queued → Sent. Only valid from the Queued state.</summary>
    public void MarkSent(DateTimeOffset now)
    {
        EnsureNotTerminal();
        Status = NotificationStatus.Sent;
        FailureReason = null;
        UpdatedAt = now;
    }

    /// <summary>Transition Queued → Failed, recording why.</summary>
    public void MarkFailed(string reason, DateTimeOffset now)
    {
        EnsureNotTerminal();
        Status = NotificationStatus.Failed;
        FailureReason = string.IsNullOrWhiteSpace(reason) ? "Unknown error" : reason;
        UpdatedAt = now;
    }

    private void EnsureNotTerminal()
    {
        if (Status is NotificationStatus.Sent or NotificationStatus.Failed)
            throw new InvalidOperationException(
                $"Notification {Id} is already in terminal state {Status} and cannot change.");
    }
}
