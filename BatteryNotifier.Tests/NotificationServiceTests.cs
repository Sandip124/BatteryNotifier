using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

[Collection("SharedState")]
public class NotificationServiceTests
{
    private static NotificationService CreateService()
    {
        var svc = NotificationService.Instance;
        svc.ClearPendingNotifications();
        svc.ThrottleInterval = TimeSpan.Zero;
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

        svc.PublishNotification(new NotificationMessageEventArgs
        {
            Message = "Initial",
            Tag = "Init"
        });

        svc.ThrottleInterval = TimeSpan.FromMinutes(10);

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
    public void Pause_DropsWhatIsStillQueued()
    {
        var svc = CreateService();
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "First", Tag = "A" });
        svc.ThrottleInterval = TimeSpan.FromMinutes(10);
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "Queued", Tag = "B" });

        var received = 0;
        void Count(object? sender, NotificationMessageEventArgs message) { received++; }
        svc.NotificationReceived += Count;
        try
        {
            svc.PauseNotifications(null);
            svc.FlushPendingNotifications();
            Assert.Equal(0, received);
        }
        finally
        {
            svc.NotificationReceived -= Count;
            svc.ResumeNotifications();
        }
    }

    [Fact]
    public void ClearPendingNotifications_DiscardsThem()
    {
        var svc = CreateService();
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "Initial", Tag = "Init" });
        svc.ThrottleInterval = TimeSpan.FromMinutes(10);
        svc.PublishNotification(new NotificationMessageEventArgs { Message = "Unplug charger", Tag = "Full" });

        int receivedCount = 0;
        EventHandler<NotificationMessageEventArgs> handler = (_, _) => receivedCount++;
        svc.NotificationReceived += handler;

        try
        {
            svc.ClearPendingNotifications();
            svc.FlushPendingNotifications();

            Assert.Equal(0, receivedCount);
        }
        finally
        {
            svc.NotificationReceived -= handler;
        }
    }
}
