using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public sealed class StartupTests : IDisposable
{
    public void Dispose() => StartupManager.SetStartup(false);

    [Fact]
    public void SetStartup_ReplacesAStaleEntry_AndRemovesIt()
    {
        Directory.CreateDirectory(StartupManager.EntryFolder);
        File.WriteAllText(StartupManager.EntryPath, "stale");

        StartupManager.SetStartup(true);

        Assert.True(StartupManager.IsStartupEnabled());
        Assert.NotEqual("stale", File.ReadAllText(StartupManager.EntryPath));

        StartupManager.SetStartup(false);

        Assert.False(StartupManager.IsStartupEnabled());
    }

    [Theory]
    [InlineData("/opt/My Apps/App", "\"/opt/My Apps/App\"", "/opt/My Apps/App")]
    [InlineData("/a$b%c\\d", @"""/a\\$b%%c\\\\d""", @"/a$b%c\\d")]
    public void LinuxAutostart_EscapesThePath(string path, string exec, string tryExec)
    {
        var lines = StartupManager.LinuxAutostart(path).ReplaceLineEndings("\n").Split('\n');

        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains($"Exec={exec}", lines);
        Assert.Contains($"TryExec={tryExec}", lines);
    }
}
