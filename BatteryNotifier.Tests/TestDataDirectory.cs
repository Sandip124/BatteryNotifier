using System.Runtime.CompilerServices;
using BatteryNotifier.Core;

namespace BatteryNotifier.Tests;

internal static class TestDataDirectory
{
    /// <summary>
    /// Runs before any test, because several of them reset and save settings: without this they
    /// overwrite the settings of the BatteryNotifier installed on this machine.
    /// </summary>
    [ModuleInitializer]
    internal static void UseTempFolder() =>
        Constants.AppDataDirectory = Directory.CreateTempSubdirectory("BatteryNotifier.Tests-").FullName;
}
