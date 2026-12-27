namespace BatteryNotifier.Core.Utils;

public static class FileSafety
{
    public const long DefaultMaxSizeBytes = 50 * 1024 * 1024;

    public static bool TryCanonicalize(string path, out string canonical)
    {
        canonical = string.Empty;
        try
        {
            var resolved = Path.GetFullPath(path);
            if (!Path.IsPathRooted(resolved)) return false;

            canonical = resolved;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSymlink(FileInfo fileInfo) => fileInfo.LinkTarget != null;

    public static bool ExceedsMaxSize(FileInfo fileInfo, long maxSizeBytes = DefaultMaxSizeBytes) =>
        fileInfo.Length > maxSizeBytes;
}
