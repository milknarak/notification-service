using NotificationService.Api.Domain;

namespace NotificationService.Api.Contracts;

public class SendNotificationRequest
{
    public List<NotificationItemDto> Notifications { get; set; } = new();
}

public class NotificationItemDto
{
    public string Recipient { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Message { get; set; } = "";
}

public class SendNotificationResponse
{
    public List<NotificationResultDto> Results { get; set; } = new();
}

public class NotificationResultDto
{
    public Guid Id { get; set; }
    public string Recipient { get; set; } = "";
    public string Channel { get; set; } = "";
    public string Status { get; set; } = "";
    public string? FailureReason { get; set; }
    public int Attempts { get; set; }

    public static NotificationResultDto From(Notification n) => new()
    {
        Id = n.Id,
        Recipient = n.Recipient,
        Channel = n.Channel.ToString(),
        Status = n.Status.ToString(),
        FailureReason = n.FailureReason,
        Attempts = n.Attempts
    };
}

public class ReportSummaryDto
{
    public int Queued { get; set; }
    public int Sent { get; set; }
    public int Failed { get; set; }
    public int Total { get; set; }
}
