using System.Security;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public static class StartupManager
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("StartupManager");
    private static string AppName => Constants.AppName;

    internal static string EntryFolder { get; set; } = SystemEntryFolder();

    internal static string EntryPath => Path.Combine(EntryFolder, EntryName);

    public static bool IsStartupEnabled() => File.Exists(EntryPath);

    public static void SetStartup(bool enabled)
    {
        try
        {
            // Compat: earlier versions registered a VBScript.
            if (OperatingSystem.IsWindows()) DeleteEntry(Path.Combine(EntryFolder, $"{AppName}.vbs"));

            if (enabled) WriteEntry();
            else DeleteEntry(EntryPath);

            Logger.Information("Startup {Action} successfully", enabled ? "enabled" : "disabled");
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to {Action} startup", enabled ? "enable" : "disable");
        }
    }

    private static void DeleteEntry(string path)
    {
        if (File.Exists(path)) File.Delete(path);
    }

    private static void WriteEntry()
    {
        Directory.CreateDirectory(EntryFolder);
#if WINDOWS
        CreateShortcut(EntryPath, ExecutablePath);
#else
        // macOS: launchd reads this file at login. launchctl load would start a second instance now, and
        // launchctl bootout would stop this one.
        var entry = OperatingSystem.IsMacOS()
            ? MacLaunchAgent(ExecutablePath, EntryPath)
            : LinuxAutostart(ExecutablePath);
        if (!File.Exists(EntryPath) || File.ReadAllText(EntryPath) != entry) File.WriteAllText(EntryPath, entry);
#endif
    }

    private static string SystemEntryFolder()
    {
        if (OperatingSystem.IsWindows()) return Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        return OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents")
            : Path.Combine(Path.GetDirectoryName(Constants.AppDataDirectory)!, "autostart");
    }

    private static string EntryName
    {
        get
        {
            if (OperatingSystem.IsWindows()) return $"{AppName}.lnk";
            return OperatingSystem.IsMacOS() ? $"com.{AppName.ToLowerInvariant()}.plist" : $"{AppName}.desktop";
        }
    }

    // Linux: an AppImage runs from a temporary mount, and only APPIMAGE names the file itself.
    private static string ExecutablePath =>
        Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage && OperatingSystem.IsLinux()
            ? appImage
            : Environment.ProcessPath ?? throw new InvalidOperationException("The path of this app is unknown.");

    // Linux: TryExec makes the desktop skip the entry when the app is gone.
    internal static string LinuxAutostart(string executablePath)
    {
        var quoted = string.Concat(executablePath.Select(c => "\"`$\\".Contains(c, StringComparison.Ordinal) ? $"\\{c}" : $"{c}"));
        return $"""
            [Desktop Entry]
            Type=Application
            Name={AppName}
            Exec="{EscapeBackslashes(quoted).Replace("%", "%%", StringComparison.Ordinal)}"
            TryExec={EscapeBackslashes(executablePath)}

            """;
    }

    private static string EscapeBackslashes(string value) => value.Replace("\\", @"\\", StringComparison.Ordinal);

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
