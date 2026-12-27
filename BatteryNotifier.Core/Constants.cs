using System.Reflection;

namespace BatteryNotifier.Core;

public static class Constants
{
    internal const string GitHubOwner = "Sandip124";
    internal const string GitHubRepo = "BatteryNotifier";
    public static readonly string SourceRepositoryUrl = $"https://github.com/{GitHubOwner}/{GitHubRepo}";

    public static readonly string ApplicationVersion = ResolveVersion();

    private static string ResolveVersion()
    {
        var version = Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        // .NET: GetEntryAssembly is null in test runners.
        version ??= Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;

        if (string.IsNullOrEmpty(version))
            return "0.0.0";

        var plusIndex = version.IndexOf('+', StringComparison.Ordinal);
        return plusIndex >= 0 ? version[..plusIndex] : version;
    }

    public const string AppName = "BatteryNotifier";

    public const int NotificationDurationMs = 30000;

    public const int DefaultNotificationTimeout = 3000;
    public const int ProcessTimeoutMs = 5000;

    public const int MaxProcessOutputLength = 32768;

    // .NET: without DoNotVerify a missing folder gives an empty path, and the data lands in the working folder.
    public static string AppDataDirectory { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        AppName);

    public static string AppTempDirectory => Path.Combine(Path.GetTempPath(), AppName);

    public static string ResolveCommand(string command)
    {
        if (OperatingSystem.IsWindows())
            return command;

        ReadOnlySpan<string> searchDirs =
        [
            "/usr/bin",
            "/usr/sbin",
            "/usr/local/bin",
            "/bin",
            "/sbin",
        ];

        foreach (var dir in searchDirs)
        {
            var fullPath = Path.Combine(dir, command);
            if (File.Exists(fullPath))
                return fullPath;
        }

        return command;
    }
}
