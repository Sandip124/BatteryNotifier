using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public static class CrashReporter
{
    private static readonly ILogger Logger = BatteryNotifierAppLogger.ForContext("CrashReporter");

    private const string CrashMarkerFileName = ".crash-report";
    private const int MaxLogLines = 200;
    private const int MaxLogFileSize = 512 * 1024;
    private const int MaxCrashMarkerSize = 64 * 1024;
    private const int MaxLineLength = 500;

    private static string DataDirectory => Constants.AppDataDirectory;

    private static string CrashMarkerPath => Path.Combine(DataDirectory, CrashMarkerFileName);

    public static void WriteCrashMarker(Exception? exception)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var content = new StringBuilder();
            content.AppendLine($"Timestamp: {DateTime.UtcNow:O}");
            content.AppendLine($"Version: {Constants.ApplicationVersion}");
            content.AppendLine($"OS: {RuntimeInformation.OSDescription}");
            content.AppendLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
            content.AppendLine();

            if (exception != null)
            {
                content.AppendLine("--- Exception ---");
                content.AppendLine(SanitizeException(exception));
            }

            File.WriteAllText(CrashMarkerPath, content.ToString());
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Could not write the crash marker");
        }
    }

    public static string? DetectPreviousCrash()
    {
        try
        {
            if (!File.Exists(CrashMarkerPath)) return null;

            var fileInfo = new FileInfo(CrashMarkerPath);
            if (fileInfo.Length > MaxCrashMarkerSize)
            {
                DeleteFileQuietly(CrashMarkerPath);
                return null;
            }

            var content = File.ReadAllText(CrashMarkerPath);
            DeleteFileQuietly(CrashMarkerPath);
            return content;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to read crash marker");
            DeleteFileQuietly(CrashMarkerPath);
            return null;
        }
    }

    private static void DeleteFileQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to delete file {Path}", path);
        }
    }

    public static string CollectSanitizedLogs()
    {
        var sb = new StringBuilder();
        var logDir = BatteryNotifierLoggerConfig.GetLogDirectory();

        sb.AppendLine("## System Info");
        sb.AppendLine($"- Version: {Constants.ApplicationVersion}");
        sb.AppendLine($"- OS: {SanitizeContent(RuntimeInformation.OSDescription)}");
        sb.AppendLine($"- Arch: {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"- Runtime: {SanitizeContent(RuntimeInformation.FrameworkDescription)}");
        sb.AppendLine();

        AppendLogFile(sb, logDir, "errors-", "## Error Log (recent)");
        AppendLogFile(sb, logDir, "app-", "## App Log (recent)");

        return sb.ToString();
    }

    private static void AppendLogFile(StringBuilder sb, string logDir, string prefix, string header)
    {
        try
        {
            if (!Directory.Exists(logDir)) return;

            var logFile = Directory.GetFiles(logDir, $"{prefix}*.log")
                .Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(?:app|errors)-\d{8}\.log$", RegexOptions.None, TimeSpan.FromSeconds(1)))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (logFile == null || !File.Exists(logFile)) return;

            var fileInfo = new FileInfo(logFile);
            if (fileInfo.Length > MaxLogFileSize)
            {
                sb.AppendLine(header);
                sb.AppendLine($"_(truncated — file is {fileInfo.Length / 1024} KB, showing last {MaxLogLines} lines)_");
                sb.AppendLine("```");
                var lines = ReadTailLines(logFile, MaxLogLines);
                foreach (var line in lines)
                    sb.AppendLine(SanitizeLine(line));
                sb.AppendLine("```");
            }
            else
            {
                var lines = File.ReadAllLines(logFile);
                var recentLines = lines.TakeLast(MaxLogLines).ToArray();

                sb.AppendLine(header);
                if (lines.Length > MaxLogLines)
                    sb.AppendLine($"_(showing last {MaxLogLines} of {lines.Length} lines)_");
                sb.AppendLine("```");
                foreach (var line in recentLines)
                    sb.AppendLine(SanitizeLine(line));
                sb.AppendLine("```");
            }
            sb.AppendLine();
        }
        catch (Exception ex)
        {
            sb.AppendLine($"{header}: _(failed to read: {SanitizeContent(ex.Message)})_");
        }
    }

    private static string[] ReadTailLines(string filePath, int lineCount)
    {
        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var allLines = new List<string>();
            string? line;
            while ((line = reader.ReadLine()) != null)
                allLines.Add(line);
            return allLines.TakeLast(lineCount).ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static string SanitizeLine(string line)
    {
        if (line.Length > MaxLineLength)
            line = line[..MaxLineLength] + "…";

        var timeout = TimeSpan.FromSeconds(1);
        line = Regex.Replace(line, @"[A-Z]:\\Users\\[^\\]+", @"<drive>:\Users\<user>", RegexOptions.IgnoreCase, timeout);
        line = Regex.Replace(line, @"/(?:home|Users)/[^/\s]+", "/<home>/<user>", RegexOptions.None, timeout);
        line = Regex.Replace(line, @"MachineName"":\s*""[^""]+""", @"MachineName"": ""<redacted>""", RegexOptions.None, timeout);
        line = Regex.Replace(line, @"AppId"":\s*""[0-9a-f\-]{36}""", @"AppId"": ""<redacted>""", RegexOptions.IgnoreCase, timeout);

        line = NeutralizeMarkdown(line);

        return line;
    }

    private static string NeutralizeMarkdown(string text)
    {
        var timeout = TimeSpan.FromSeconds(1);

        text = Regex.Replace(text, @"<[^>]+>", "", RegexOptions.None, timeout);
        text = text.Replace("<", "<\u200B", StringComparison.Ordinal);

        text = Regex.Replace(text, @"\[(?<text>[^\]]*)\]\((?<url>[^)]*)\)", "⟦${text}⟧(${url})", RegexOptions.None, timeout);

        text = Regex.Replace(text, @"!\[(?<text>[^\]]*)\]\((?<url>[^)]*)\)", "⟦img:${text}⟧(${url})", RegexOptions.None, timeout);

        text = text.Replace("](", "]\u200B(", StringComparison.Ordinal);

        var urlRegex = new Regex(@"(?:https?://|www\.)\S*", RegexOptions.IgnoreCase, timeout);
        text = urlRegex.Replace(text, match =>
        {
            var url = match.Value;
            if (url.StartsWith(Constants.SourceRepositoryUrl, StringComparison.OrdinalIgnoreCase))
                return url;
            // GitHub: a zero-width space stops a URL from becoming a link.
            return url.Replace("://", ":/\u200B/", StringComparison.Ordinal)
                .Replace("www.", "www\u200B.", StringComparison.OrdinalIgnoreCase);
        });

        return text;
    }

    private static string SanitizeContent(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Length > MaxLineLength)
            value = value[..MaxLineLength] + "…";
        return NeutralizeMarkdown(value);
    }

    private static string SanitizeException(Exception exception)
    {
        var sb = new StringBuilder();
        var current = exception;
        int depth = 0;

        while (current != null && depth < 5)
        {
            if (depth > 0) sb.AppendLine("--- Inner Exception ---");
            sb.AppendLine($"Type: {current.GetType().FullName}");
            sb.AppendLine($"Message: {SanitizeLine(current.Message)}");
            if (current.StackTrace != null)
            {
                sb.AppendLine("StackTrace:");
                foreach (var frame in current.StackTrace.Split('\n'))
                    sb.AppendLine(SanitizeLine(frame.TrimEnd()));
            }
            current = current.InnerException;
            depth++;
        }

        return sb.ToString();
    }

    public static string BuildCrashReport(string crashDetails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("## Crash Report");
        sb.AppendLine();
        sb.AppendLine("```");
        foreach (var line in crashDetails.Split('\n'))
            sb.AppendLine(SanitizeLine(line.TrimEnd()));
        sb.AppendLine("```");
        sb.AppendLine();
        sb.Append(CollectSanitizedLogs());
        return sb.ToString();
    }

    public static string SaveReportToFile(string report)
    {
        try
        {
            var reportsDir = Path.Combine(DataDirectory, "Reports");
            Directory.CreateDirectory(reportsDir);

            var fileName = $"report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.md";
            var filePath = Path.Combine(reportsDir, fileName);

            File.WriteAllText(filePath, report);

            var oldReports = Directory.GetFiles(reportsDir, "report-*.md")
                .OrderByDescending(f => f)
                .Skip(10);
            foreach (var old in oldReports)
            {
                DeleteFileQuietly(old);
            }

            return filePath;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to save report to file");
            return string.Empty;
        }
    }
}
