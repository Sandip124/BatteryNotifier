using System.Runtime.CompilerServices;

namespace BatteryNotifier.Tests;

internal static class RepositoryRoot
{
    internal static string Path { get; } = Directory.GetParent(ThisFile())!.Parent!.FullName;

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
