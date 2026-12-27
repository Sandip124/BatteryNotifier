using System.Reflection;
using BatteryNotifier.Core.Services;

namespace BatteryNotifier.Tests;

public class CrashReporterSanitizationTests
{
    private static string SanitizeLine(string line) =>
        (string)typeof(CrashReporter)
            .GetMethod("SanitizeLine", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [line])!;

    private static string NeutralizeMarkdown(string text) =>
        (string)typeof(CrashReporter)
            .GetMethod("NeutralizeMarkdown", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [text])!;

    private static string SanitizeContent(string value) =>
        (string)typeof(CrashReporter)
            .GetMethod("SanitizeContent", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [value])!;

    [Theory]
    [InlineData(@"Error at C:\Users\Alice\Projects\app.cs", "Alice")]
    [InlineData(@"File: C:\Users\Bob\Desktop\file.txt", "Bob")]
    [InlineData("/home/alice/projects/app.cs", "alice")]
    [InlineData("/Users/bob/Desktop/file.txt", "bob")]
    public void SanitizeLine_RemovesUsernames(string input, string username)
    {
        var result = SanitizeLine(input);
        Assert.DoesNotContain(username, result);
    }

    [Fact]
    public void SanitizeLine_RedactsMachineName()
    {
        var input = "MachineName\": \"MY-WORKSTATION\" something";
        var result = SanitizeLine(input);
        Assert.DoesNotContain("MY-WORKSTATION", result);
    }

    [Fact]
    public void SanitizeLine_RedactsAppId()
    {
        var input = "AppId\": \"12345678-1234-1234-1234-123456789abc\" data";
        var result = SanitizeLine(input);
        Assert.DoesNotContain("12345678-1234-1234-1234-123456789abc", result);
    }

    [Fact]
    public void SanitizeLine_LongLine_IsTruncated()
    {
        var longLine = new string('A', 600);
        var result = SanitizeLine(longLine);
        Assert.True(result.Length <= 510);
        Assert.EndsWith("…", result);
    }

    [Fact]
    public void SanitizeLine_ShortLine_NotTruncated()
    {
        var shortLine = "Short log entry";
        var result = SanitizeLine(shortLine);
        Assert.Equal(shortLine, result);
    }

    [Fact]
    public void NeutralizeMarkdown_RemovesHtmlTags()
    {
        Assert.DoesNotContain("<script>", NeutralizeMarkdown("<script>alert(1)</script>"));
        Assert.DoesNotContain("<img", NeutralizeMarkdown("<img src=x onerror=alert(1)>"));
        Assert.DoesNotContain("<a", NeutralizeMarkdown("<a href='evil.com'>click</a>"));
    }

    [Fact]
    public void NeutralizeMarkdown_BreaksMarkdownLinks()
    {
        var result = NeutralizeMarkdown("[Click me](https://evil.com)");
        Assert.Contains("⟦Click me⟧", result);
        Assert.DoesNotContain("[Click me]", result);
    }

    [Fact]
    public void NeutralizeMarkdown_BreaksMarkdownImages()
    {
        var result = NeutralizeMarkdown("![alt text](https://evil.com/image.png)");
        Assert.DoesNotContain("![alt text]", result);
    }

    [Fact]
    public void NeutralizeMarkdown_BreaksExternalUrls()
    {
        var result = NeutralizeMarkdown("Visit https://attacker.com/payload");
        Assert.Contains("\u200B", result);
    }

    [Fact]
    public void NeutralizeMarkdown_AllowsTrustedRepoUrl()
    {
        var repoUrl = "https://github.com/Sandip124/BatteryNotifier/issues/123";
        var result = NeutralizeMarkdown($"See {repoUrl}");
        Assert.Contains(repoUrl, result);
    }

    [Fact]
    public void NeutralizeMarkdown_PlainText_Unchanged()
    {
        var text = "Normal log line with no special chars 2024-01-15 10:30:00";
        Assert.Equal(text, NeutralizeMarkdown(text));
    }

    [Fact]
    public void SanitizeContent_Empty_ReturnsEmpty()
    {
        Assert.Equal("", SanitizeContent(""));
    }

    [Fact]
    public void SanitizeContent_Null_ReturnsEmpty()
    {
        var result = (string)typeof(CrashReporter)
            .GetMethod("SanitizeContent", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [null!])!;
        Assert.Equal("", result);
    }

    [Fact]
    public void SanitizeContent_LongValue_Truncated()
    {
        var longValue = new string('X', 600);
        var result = SanitizeContent(longValue);
        Assert.True(result.Length <= 510);
    }

    [Fact]
    public void BuildCrashReport_SanitizesCrashDetails()
    {
        var crashDetails = "Error at C:\\Users\\SecretUser\\project\\file.cs\n" +
            "MachineName\": \"SECRET-PC\"\n" +
            "<script>alert('xss')</script>";

        var report = CrashReporter.BuildCrashReport(crashDetails);

        Assert.DoesNotContain("SecretUser", report);
        Assert.DoesNotContain("SECRET-PC", report);
        Assert.DoesNotContain("<script>", report);
        Assert.Contains("Crash Report", report);
    }

    [Fact]
    public void SaveReportToFile_CreatesFile()
    {
        var report = "Test report content";
        var path = CrashReporter.SaveReportToFile(report);

        try
        {
            Assert.False(string.IsNullOrEmpty(path));
            Assert.True(File.Exists(path));

            var content = File.ReadAllText(path);
            Assert.Equal(report, content);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
