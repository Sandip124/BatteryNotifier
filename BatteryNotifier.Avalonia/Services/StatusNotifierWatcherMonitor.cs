using System;
using System.Threading.Tasks;
using BatteryNotifier.Core.Logger;
using Serilog;
using Tmds.DBus.Protocol;

namespace BatteryNotifier.Avalonia.Services;

// Linux: Avalonia offers the tray icon once, when it is constructed. A host that starts later never sees it.
internal sealed class StatusNotifierWatcherMonitor : IDisposable
{
    private const string DBusService = "org.freedesktop.DBus";
    private const string DBusPath = "/org/freedesktop/DBus";
    private const string WatcherName = "org.kde.StatusNotifierWatcher";

    private static readonly ILogger Logger =
        BatteryNotifierAppLogger.ForContext<StatusNotifierWatcherMonitor>();

    private bool _disposed;

    public event Action<bool>? AvailabilityChanged;

    private bool _isAvailable;

    public void Start()
    {
        if (!OperatingSystem.IsLinux()) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var connection = DBusConnection.Session;
                await connection.ConnectAsync().ConfigureAwait(false);
                await WatchOwnerChangesAsync(connection).ConfigureAwait(false);

                // Linux: query after subscribing, or a host that appears in between is missed.
                SetAvailability(await HasOwnerAsync(connection).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                Logger.Warning(ex, "Could not monitor {Watcher}; tray icon recovery is disabled",
                    WatcherName);
            }
        });
    }

    private async Task WatchOwnerChangesAsync(DBusConnection connection)
    {
        var rule = new MatchRule
        {
            Type = MessageType.Signal,
            Sender = DBusService,
            Path = DBusPath,
            Interface = DBusService,
            Member = "NameOwnerChanged",
            Arg0 = WatcherName,
        };

        await connection.AddMatchAsync(
            rule,
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                reader.ReadString();
                reader.ReadString();
                return reader.ReadString().Length > 0;
            },
            (Notification<bool> change) =>
            {
                if (change.HasValue)
                    SetAvailability(change.Value);
                else
                    Logger.Warning(change.Exception, "{Watcher} owner-change watch faulted", WatcherName);
            }).ConfigureAwait(false);
    }

    private static async Task<bool> HasOwnerAsync(DBusConnection connection)
    {
        return await connection.CallMethodAsync(
            CreateNameHasOwnerMessage(connection),
            static (Message message, object? _) => message.GetBodyReader().ReadBool())
            .ConfigureAwait(false);
    }

    // .NET: MessageWriter is a ref struct and cannot live across an await.
    private static MessageBuffer CreateNameHasOwnerMessage(DBusConnection connection)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(
            destination: DBusService,
            path: DBusPath,
            @interface: DBusService,
            member: "NameHasOwner",
            signature: "s");
        writer.WriteString(WatcherName);
        return writer.CreateMessage();
    }

    private void SetAvailability(bool available)
    {
        if (_disposed || available == _isAvailable) return;

        _isAvailable = available;
        Logger.Information("SNI host {State} ({Watcher})",
            available ? "available" : "gone", WatcherName);

        AvailabilityChanged?.Invoke(available);
    }

    public void Dispose()
    {
        _disposed = true;
        AvailabilityChanged = null;
    }
}
