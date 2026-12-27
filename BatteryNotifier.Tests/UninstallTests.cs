using System.Xml.Linq;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Tests;

public sealed class UninstallTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("BatteryNotifier.Uninstall & ' ").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void DeleteFolders_RemovesEverythingInThemAndSkipsMissingOnes()
    {
        var settings = Path.Combine(_folder, "settings");
        Directory.CreateDirectory(Path.Combine(settings, "Logs"));
        File.WriteAllText(Path.Combine(settings, "Logs", "app.log"), "log");

        Uninstaller.DeleteFolders(Path.Combine(_folder, "missing"), settings);

        Assert.False(Directory.Exists(settings));
        Assert.True(Directory.Exists(_folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MacLaunchAgent_StartsTheApp_OrDeletesItselfWhenTheAppIsGone(bool installed)
    {
        if (OperatingSystem.IsWindows()) return;

        var app = Path.Combine(_folder, "App");
        var started = Path.Combine(_folder, "started");
        var agent = Path.Combine(_folder, "agent.plist");
        if (installed)
        {
            File.WriteAllText(app, "#!/bin/sh\ntouch \"${0%/*}/started\"\n");
            File.SetUnixFileMode(app, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        File.WriteAllText(agent, StartupManager.MacLaunchAgent(app, agent));

        var command = XDocument.Load(agent).Descendants("array").First().Elements("string").Select(e => e.Value).ToArray();
        ProcessRunner.Run(command[0], command[1..]);

        Assert.Equal(installed, File.Exists(started));
        Assert.Equal(installed, File.Exists(agent));
    }
}
