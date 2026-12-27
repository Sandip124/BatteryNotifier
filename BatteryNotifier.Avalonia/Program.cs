using System;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using ReactiveUI.Avalonia;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Services;
using Serilog;
using Velopack;

namespace BatteryNotifier.Avalonia;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
            velopack.OnBeforeUninstallFastCallback(_ => Uninstaller.RemoveLeftovers());
        velopack.Run();

        BatteryNotifierLoggerConfig.InitializeLogger();
        BatteryNotifierAppLogger.LogStartup();

        using var mutex = new Mutex(true, "BatteryNotifier_SingleInstance_A7F2C3D4", out bool isNew);

        if (!isNew)
        {
            Console.WriteLine("BatteryNotifier is already running.");
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fatal(
                e.ExceptionObject as Exception ?? new InvalidOperationException(e.ExceptionObject?.ToString()),
                "Unhandled AppDomain exception (terminating: {IsTerminating})", e.IsTerminating);
            CrashReporter.WriteCrashMarker(e.ExceptionObject as Exception);
            BatteryNotifierLoggerConfig.ShutdownLogger();
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // Linux: Avalonia looks for the Unity global menu, which GNOME does not have. The error is
            // harmless.
            if (e.Exception.InnerException is Tmds.DBus.Protocol.DBusErrorReplyException dbus
                && dbus.ErrorName == "org.freedesktop.DBus.Error.ServiceUnknown")
            {
                e.SetObserved();
                return;
            }

            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            BatteryNotifierAppLogger.LogShutdown();
            BatteryNotifierLoggerConfig.ShutdownLogger();
        }
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        // Linux: on Wayland, Mutter decorates XWayland windows whatever the app asks, so force X11.
        if (OperatingSystem.IsLinux() &&
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
        }

        return AppBuilder.Configure<App>()
            .WithInterFont()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace()
            .UseReactiveUI(rx => rx.WithExceptionHandler(Observer.Create<Exception>(ex =>
                Log.Error(ex, "Unhandled exception in reactive pipeline"))));
    }
}
