using System.Diagnostics;
using BatteryNotifier.Core.Utils;

namespace BatteryNotifier.Tests;

public class ProcessRunnerTests
{
    private static readonly string[] SleepArguments = OperatingSystem.IsWindows() ? ["-n", "30", "127.0.0.1"] : ["30"];
    private static readonly string SleepCommand = OperatingSystem.IsWindows() ? "ping" : "sleep";

    [Fact]
    public void Succeeds_StopsAHungProcessAtTheTimeout()
    {
        var clock = Stopwatch.StartNew();

        Assert.False(ProcessRunner.Succeeds(300, SleepCommand, SleepArguments));
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.2, 10);
    }

    [Fact]
    public void Succeeds_ReportsTheExitCode()
    {
        Assert.True(ProcessRunner.Succeeds(10_000, "hostname"));
        Assert.False(ProcessRunner.Succeeds(10_000, "hostname", "--no-such-option"));
    }

    [Fact]
    public void Run_ReturnsTheOutput() =>
        Assert.NotEmpty(ProcessRunner.Run("hostname"));

    [Fact]
    public void MissingCommand_DoesNotThrow()
    {
        Assert.Empty(ProcessRunner.Run("no-such-command"));
        Assert.False(ProcessRunner.Succeeds(1_000, "no-such-command"));
    }
}
