using System.Reflection;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class SystemStateDetectorTests
{
    [Theory]
    [InlineData("IsWindowsDndActive")]
    [InlineData("IsWindowsFullscreenActive")]
    public void Windows_AnswersTheSystemCall(string check)
    {
        if (!OperatingSystem.IsWindows()) return;

        var method = typeof(SystemStateDetector).GetMethod(check, BindingFlags.NonPublic | BindingFlags.Static);

        Assert.NotNull(method);
        Assert.IsType<bool>(method.Invoke(null, null));
    }
}
