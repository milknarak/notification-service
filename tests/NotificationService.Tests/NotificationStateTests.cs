using NotificationService.Api.Domain;
using Xunit;

namespace NotificationService.Tests;

/// <summary>Core state-machine logic on the Notification entity.</summary>
public class NotificationStateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateQueued_StartsInQueuedStateWithZeroAttempts()
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);

        Assert.Equal(NotificationStatus.Queued, n.Status);
        Assert.Equal(0, n.Attempts);
        Assert.Null(n.FailureReason);
        Assert.NotEqual(Guid.Empty, n.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateQueued_RejectsBlankRecipient(string recipient)
    {
        Assert.Throws<ArgumentException>(() =>
            Notification.CreateQueued(recipient, NotificationChannel.Sms, "hi", T0));
    }

    [Fact]
    public void CreateQueued_RejectsBlankMessage()
    {
        Assert.Throws<ArgumentException>(() =>
            Notification.CreateQueued("a@b.com", NotificationChannel.Email, "  ", T0));
    }

    [Fact]
    public void MarkSent_FromQueued_TransitionsToSent()
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);

        n.RecordAttempt(T0);
        n.MarkSent(T0);

        Assert.Equal(NotificationStatus.Sent, n.Status);
        Assert.Equal(1, n.Attempts);
        Assert.Null(n.FailureReason);
    }

    [Fact]
    public void MarkFailed_RecordsReason()
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);

        n.RecordAttempt(T0);
        n.MarkFailed("503 timeout", T0);

        Assert.Equal(NotificationStatus.Failed, n.Status);
        Assert.Equal("503 timeout", n.FailureReason);
    }

    [Fact]
    public void RecordAttempt_IncrementsAndUpdatesTimestamp()
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);
        var later = T0.AddSeconds(5);

        n.RecordAttempt(later);

        Assert.Equal(1, n.Attempts);
        Assert.Equal(later, n.UpdatedAt);
    }

    [Fact]
    public void TerminalState_CannotTransitionAgain()
    {
        var n = Notification.CreateQueued("a@b.com", NotificationChannel.Email, "hi", T0);
        n.MarkSent(T0);

        Assert.Throws<InvalidOperationException>(() => n.MarkFailed("x", T0));
        Assert.Throws<InvalidOperationException>(() => n.MarkSent(T0));
        Assert.Throws<InvalidOperationException>(() => n.RecordAttempt(T0));
    }
}
