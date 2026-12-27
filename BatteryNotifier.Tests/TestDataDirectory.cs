using System.Runtime.CompilerServices;
using BatteryNotifier.Core;

namespace BatteryNotifier.Tests;

internal static class TestDataDirectory
{
    // .NET: a module initializer runs before any test. Without it the tests overwrite the real settings on
    // this machine.
    [ModuleInitializer]
    internal static void UseTempFolder() =>
        Constants.AppDataDirectory = Directory.CreateTempSubdirectory("BatteryNotifier.Tests-").FullName;
}
