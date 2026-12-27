using Serilog;

namespace BatteryNotifier.Core.Logger;

public static class BatteryNotifierAppLogger
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ILogger> Loggers = new();

    public static ILogger ForContext<T>()
    {
        var typeName = typeof(T).Name;
        return Loggers.GetOrAdd(typeName, static _ => Log.ForContext<T>());
    }

    public static ILogger ForContext(string contextName)
    {
        return Loggers.GetOrAdd(contextName, static name => Log.ForContext("SourceContext", name));
    }

    public static void LogStartup() => Log.Information("=== APPLICATION STARTUP ===");
    public static void LogShutdown() => Log.Information("=== APPLICATION SHUTDOWN ===");
}
