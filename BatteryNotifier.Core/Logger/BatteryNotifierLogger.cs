using Serilog;

namespace BatteryNotifier.Core.Logger;

public static class BatteryNotifierAppLogger
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ILogger> _loggers = new();

    public static ILogger ForContext<T>()
    {
        var typeName = typeof(T).Name;
        return _loggers.GetOrAdd(typeName, static _ => Log.ForContext<T>());
    }

    public static ILogger ForContext(string contextName)
    {
        return _loggers.GetOrAdd(contextName, static name => Log.ForContext("SourceContext", name));
    }

    public static void Debug(string message) => Log.Debug(message);
    public static void Debug(string template, params object[] args) => Log.Debug(template, args);
        
    public static void Info(string message) => Log.Information(message);
    public static void Info(string template, params object[] args) => Log.Information(template, args);
        
    public static void Warning(string message) => Log.Warning(message);
    public static void Warning(string template, params object[] args) => Log.Warning(template, args);
        
    public static void Error(string message) => Log.Error(message);
    public static void Error(Exception ex, string message) => Log.Error(ex, message);
    public static void Error(Exception ex, string template, params object[] args) => Log.Error(ex, template, args);
        
    public static void Fatal(string message) => Log.Fatal(message);
    public static void Fatal(Exception ex, string message) => Log.Fatal(ex, message);
    public static void Fatal(Exception ex, string template, params object[] args) => Log.Fatal(ex, template, args);

    public static void LogStartup() => Log.Information("=== APPLICATION STARTUP ===");
    public static void LogShutdown() => Log.Information("=== APPLICATION SHUTDOWN ===");
}
