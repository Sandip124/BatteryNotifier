using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

[Collection("NotificationService")]
public class NotificationServiceTests
{
    private static NotificationService CreateService()
    {
        var svc = NotificationService.Instance;
        svc.ClearPendingNotifications();
        svc.ResetAllTrackers();
        // Disable throttling by default so tests aren't affected by _lastNotificationTime
        svc.SetThrottleInterval(TimeSpan.Zero);
        return svc;
    }

    [Fact]
    public void PublishNotification_FirstNotification_IsEmitted()
    {
        var svc = CreateService();
        NotificationMessageEventArgs? received = null;
        EventHandler<NotificationMessageEventArgs> handler = (_, msg) => received = msg;
        svc.NotificationReceived += handler;

        try
        {
            svc.PublishNotification(new NotificationMessageEventArgs { Message = "Test message", Tag = "TestTag" });

            Assert.NotNull(received);
            Assert.Equal("Test message", received.Message);
            Assert.Equal("TestTag", received.Tag);
        }
        finally
        {
            svc.NotificationReceived -= handler;
        }
    }

    [Fact]
    public void PublishNotification_DifferentTags_BothEmitted()
    {
        var svc = CreateService();
        int receivedCount = 0;
        EventHandler<NotificationMessageEventArgs> handler = (_, _) => receivedCount++;
        svc.NotificationReceived += handler;

        try
        {
            svc.PublishNotification(new NotificationMessageEventArgs { Message = "Message A", Tag = "TagA" });
            svc.PublishNotification(new NotificationMessageEventArgs { Message = "Message B", Tag = "TagB" });

            Assert.Equal(2, receivedCount);
        }
        finally
        {
            svc.NotificationReceived -= handler;
        }
    }

    [Fact]
    public void FlushPendingNotifications_EmitsHighestPriority()
    {
        var svc = CreateService();

        // First notification to set _lastNotificationTime
        svc.PublishNotification(new NotificationMessageEventArgs
        {
            Message = "Initial",
            Tag = "Init"
        });

        // Now set throttle high so next notifications are pending
        svc.SetThrottleInterval(TimeSpan.FromMinutes(10));

        svc.PublishNotification(new NotificationMessageEventArgs
        {
            Message = "Low priority",
            Tag = "Low",
            Priority = NotificationPriority.Low
        });

        svc.PublishNotification(new NotificationMessageEventArgs
        {
            Message = "High priority",
            Tag = "High",
            Priority = NotificationPriority.High
        });

        NotificationMessageEventArgs? flushed = null;
        EventHandler<NotificationMessageEventArgs> handler = (_, msg) => flushed = msg;
        svc.NotificationReceived += handler;

        try
        {
            svc.FlushPendingNotifications();

            Assert.NotNull(flushed);
            Assert.Equal("High priority", flushed.Message);
        }
        finally
        {
            svc.NotificationReceived -= handler;
        }
    }

    [Fact]
    public void ResetAllTrackers_DiscardsPendingNotifications()
    {
        // On a charger plug/unplug a pending notification must be discarded, so a stale toast
        // isn't delivered after the state it referred to changed.
        var svc = CreateService();
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "Initial", Tag = "Init" });
        svc.SetThrottleInterval(TimeSpan.FromMinutes(10));
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "Unplug charger", Tag = "Full" });

        int receivedCount = 0;
        EventHandler<NotificationMessageEventArgs> handler = (_, _) => receivedCount++;
        svc.NotificationReceived += handler;

        try
        {
            svc.ResetAllTrackers();
            svc.FlushPendingNotifications();

            Assert.Equal(0, receivedCount);
        }
        finally
        {
            svc.NotificationReceived -= handler;
        }
    }
}
