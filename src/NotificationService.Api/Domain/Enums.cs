namespace NotificationService.Api.Domain;

/// <summary>Lifecycle status of a single notification.</summary>
public enum NotificationStatus
{
    Queued = 0,
    Sent = 1,
    Failed = 2
}

/// <summary>Delivery channel for a notification.</summary>
public enum NotificationChannel
{
    Email = 0,
    Sms = 1
}