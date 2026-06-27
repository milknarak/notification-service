using NotificationService.Api.Domain;
using NotificationService.Api.Services;
using Xunit;

namespace NotificationService.Tests;

public class ReportTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Notification Make(NotificationStatus target)
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);
        switch (target)
        {
            case NotificationStatus.Sent:
                n.RecordAttempt(T0);
                n.MarkSent(T0);
                break;
            case NotificationStatus.Failed:
                n.RecordAttempt(T0);
                n.MarkFailed("boom", T0);
                break;
        }
        return n;
    }

    [Fact]
    public async Task Summary_CountsByStatus()
    {
        using var db = new TestDb();
        db.Context.Notifications.AddRange(
            Make(NotificationStatus.Sent),
            Make(NotificationStatus.Sent),
            Make(NotificationStatus.Sent),
            Make(NotificationStatus.Failed),
            Make(NotificationStatus.Queued));
        await db.Context.SaveChangesAsync();

        var summary = await ReportService.GetSummaryAsync(db.Context, CancellationToken.None);

        Assert.Equal(3, summary.Sent);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Queued);
        Assert.Equal(5, summary.Total);
    }

    [Fact]
    public async Task Summary_EmptyStore_AllZero()
    {
        using var db = new TestDb();

        var summary = await ReportService.GetSummaryAsync(db.Context, CancellationToken.None);

        Assert.Equal(0, summary.Total);
    }
}
