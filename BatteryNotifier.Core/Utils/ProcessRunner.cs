using System.Diagnostics;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Utils;

public static class ProcessRunner
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("ProcessRunner");

    internal static Func<ProcessStartInfo, Process?> Launcher { get; set; } = Process.Start;

    public static void Open(string fileOrUrl)
    {
        if (OperatingSystem.IsWindows())
            Launch(new ProcessStartInfo(fileOrUrl) { UseShellExecute = true });
        else
            Launch(Command(OperatingSystem.IsMacOS() ? "open" : "xdg-open", fileOrUrl));
    }

    public static void ShowInFileManager(string file)
    {
        if (OperatingSystem.IsWindows())
            Launch(Command("explorer", "/select,", file));
        else if (OperatingSystem.IsMacOS())
            Launch(Command("open", "-R", file));
        else
            Launch(Command("xdg-open", Path.GetDirectoryName(file)!));
    }

    internal static string Run(string command, params string[] args)
    {
        try
        {
            var start = Command(command, args);
            start.RedirectStandardOutput = true;
            using var process = Process.Start(start)!;

            // .NET: a blocking read would wait on a hung process before any timeout applied.
            var output = process.StandardOutput.ReadToEndAsync();
            if (!output.Wait(Constants.ProcessTimeoutMs))
            {
                process.Kill();
                Logger.Debug("Killed timed-out subprocess: {Command}", command);
                return string.Empty;
            }

            return output.Result.Length > Constants.MaxProcessOutputLength
                ? output.Result[..Constants.MaxProcessOutputLength]
                : output.Result;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Subprocess failed: {Command}", command);
            return string.Empty;
        }
    }

    internal static bool Succeeds(int timeoutMs, string command, params string[] args)
    {
        try
        {
            var start = Command(command, args);
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using var process = Process.Start(start)!;

            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();

            if (process.WaitForExit(timeoutMs))
                return process.ExitCode == 0;

            process.Kill();
            return false;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Subprocess failed: {Command}", command);
            return false;
        }
    }

    private static ProcessStartInfo Command(string command, params string[] args) =>
        new(Constants.ResolveCommand(command), args) { UseShellExecute = false, CreateNoWindow = true };

    private static void Launch(ProcessStartInfo start)
    {
        try
        {
            using var process = Launcher(start);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not start {Command}", start.FileName);
        }
    }
}
