using BatteryNotifier.Core.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using BatteryNotifier.Core.Diagnostics;
using BatteryNotifier.Core.Logger;

namespace BatteryNotifier.Avalonia.Services;

public static class DiagnosticsCommand
{
    public static IReadOnlyList<DisplayInfo>? DisplaysFrom(Window? window)
    {
        var screens = window?.Screens?.All;
        if (screens is not { Count: > 0 }) return null;

        return screens.Select(s => new DisplayInfo(
            s.DisplayName, s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height, s.Scaling, s.IsPrimary))
            .ToList();
    }

    public static void Generate()
    {
        try
        {
            var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            var path = SystemDiagnostics.WriteReport(DisplaysFrom(window), includeLiveState: true);
            ProcessRunner.Open(Path.GetDirectoryName(path)!);
        }
        catch (Exception ex)
        {
            BatteryNotifierAppLogger.ForContext("DiagnosticsCommand").Warning(ex, "Failed to generate diagnostics report");
        }
    }
}
