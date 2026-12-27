using System.Runtime.CompilerServices;
using BatteryNotifier.Core;
using BatteryNotifier.Core.Services;
using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Tests;

internal static class TestDataDirectory
{
    // .NET: a module initializer runs before any test. Without it the tests overwrite the real settings on
    // this machine and open real windows.
    [ModuleInitializer]
    internal static void IsolateFromThisMachine()
    {
        Constants.AppDataDirectory = Directory.CreateTempSubdirectory("BatteryNotifier.Tests-").FullName;
        StartupManager.EntryFolder = Path.Combine(Constants.AppDataDirectory, "startup");
        ProcessRunner.Launcher = _ => null;
    }
}
