using System.Diagnostics;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Utils;

/// <summary>
/// Runs a subprocess with ArgumentList (no shell injection), bounded output, and enforced timeout.
/// </summary>
internal static class ProcessRunner
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("ProcessRunner");

    internal static string Run(string command, params string[] args)
    {
        try
        {
            using var process = new Process();
            var psi = new ProcessStartInfo
            {
                FileName = Constants.ResolveCommand(command),
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);
            process.StartInfo = psi;
            process.Start();

            // Read asynchronously: a blocking read would wait on a hung process before any timeout applied.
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
}