using System;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using ReactiveUI.Avalonia;
using BatteryNotifier.Core.Logger;
using BatteryNotifier.Core.Services;
using ReactiveUI;
using Velopack;

namespace BatteryNotifier.Avalonia;

sealed class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();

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
            BatteryNotifierAppLogger.Fatal(
                e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()),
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

            BatteryNotifierAppLogger.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            BatteryNotifierAppLogger.Fatal(ex, "Fatal exception in application lifetime");
            CrashReporter.WriteCrashMarker(ex);
            throw;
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
                BatteryNotifierAppLogger.Error(ex, "Unhandled exception in reactive pipeline"))));
    }
}
