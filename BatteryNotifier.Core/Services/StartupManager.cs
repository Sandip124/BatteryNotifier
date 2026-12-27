using System.Security;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public static class StartupManager
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("StartupManager");
    private static string AppName => Constants.AppName;

    public static void SetStartup(bool enabled)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                SetWindowsStartup(enabled);
            }
            else if (OperatingSystem.IsMacOS())
            {
                SetMacStartup(enabled);
            }
            Logger.Information("Startup {Action} successfully", enabled ? "enabled" : "disabled");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to {Action} startup", enabled ? "enable" : "disable");
        }
    }

    private static void SetWindowsStartup(bool enabled)
    {
        try
        {
            var startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(startupDir)) return;

            var lnkFile = Path.Combine(startupDir, $"{AppName}.lnk");

            // Compat: earlier versions registered a VBScript.
            var oldVbsFile = Path.Combine(startupDir, $"{AppName}.vbs");
            if (File.Exists(oldVbsFile))
            {
                File.Delete(oldVbsFile);
            }

            if (enabled)
            {
                var executablePath = GetExecutablePath();
                if (string.IsNullOrEmpty(executablePath)) return;

#if WINDOWS
                CreateShortcut(lnkFile, executablePath);
#endif
            }
            else
            {
                if (File.Exists(lnkFile))
                {
                    File.Delete(lnkFile);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to set Windows startup");
        }
    }

    private static void SetMacStartup(bool enabled)
    {
        try
        {
            // macOS: launchd reads this file at login. launchctl load would start a second instance now, and
            // launchctl bootout would stop this one.
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(MacLaunchAgentPath)!);
                File.WriteAllText(MacLaunchAgentPath, MacLaunchAgent(GetExecutablePath(), MacLaunchAgentPath));
            }
            else
            {
                File.Delete(MacLaunchAgentPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to set macOS startup");
        }
    }

    private static string MacLaunchAgentPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "Library", "LaunchAgents", $"com.{AppName.ToLowerInvariant()}.plist");

    // macOS: moving an app to the Trash runs none of its code, so the entry removes itself at the next login.
    internal static string MacLaunchAgent(string executablePath, string agentPath) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>com.{AppName.ToLowerInvariant()}</string>
            <key>AssociatedBundleIdentifiers</key>
            <string>com.batterynotifier.app</string>
            <key>ProgramArguments</key>
            <array>
                <string>/bin/sh</string>
                <string>-c</string>
                <string>[ -x "$0" ] &amp;&amp; exec "$0"; rm -f "$1"</string>
                <string>{SecurityElement.Escape(executablePath)}</string>
                <string>{SecurityElement.Escape(agentPath)}</string>
            </array>
            <key>RunAtLoad</key>
            <true/>
        </dict>
        </plist>
        """;

    public static void UpgradeOldEntry()
    {
        try
        {
            var isOld = OperatingSystem.IsWindows()
                ? File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), $"{AppName}.vbs"))
                : OperatingSystem.IsMacOS() && File.Exists(MacLaunchAgentPath)
                    && !File.ReadAllText(MacLaunchAgentPath).Contains("/bin/sh", StringComparison.Ordinal);
            if (isOld) SetStartup(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning(ex, "Could not read the startup entry");
        }
    }

    private static string GetExecutablePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath))
        {
            return processPath;
        }

        return System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
    }

    public static bool IsStartupEnabled()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return IsWindowsStartupEnabled();
            }
            else if (OperatingSystem.IsMacOS())
            {
                return File.Exists(MacLaunchAgentPath);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to check startup status");
        }

        return false;
    }

    private static bool IsWindowsStartupEnabled()
    {
        try
        {
            var startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (string.IsNullOrEmpty(startupDir)) return false;

            if (File.Exists(Path.Combine(startupDir, $"{AppName}.lnk")))
                return true;

            return File.Exists(Path.Combine(startupDir, $"{AppName}.vbs"));
        }
        catch
        {
            return false;
        }
    }

#if WINDOWS
    private static void CreateShortcut(string lnkPath, string targetPath)
    {
        using var shortcut = new WindowsShortcutFactory.WindowsShortcut
        {
            Path = targetPath,
            WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "",
            Description = "BatteryNotifier - Battery monitoring app"
        };
        shortcut.Save(lnkPath);
    }
#endif
}
