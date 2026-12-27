namespace BatteryNotifier.Core.Services;

public static class Uninstaller
{
    public static void RemoveLeftovers()
    {
        StartupManager.SetStartup(false);
        DeleteFolders(Constants.AppDataDirectory, Constants.AppTempDirectory);
    }

    internal static void DeleteFolders(params string[] folders)
    {
        foreach (var folder in folders)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Serilog.Log.Warning(ex, "Could not delete {Folder}", folder);
            }
        }
    }
}
