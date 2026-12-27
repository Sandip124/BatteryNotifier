using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace BatteryNotifier.Tests;

public partial class RepositoryDocsTests
{
    [Fact]
    public void ClaudeMd_NamesOnlySourceFilesThatExist()
    {
        var root = Path.GetDirectoryName(Path.GetDirectoryName(ThisFile()))!;
        var existing = Directory.EnumerateDirectories(root, "BatteryNotifier.*")
            .SelectMany(project => Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories))
            .Select(Path.GetFileName)
            .ToHashSet();
        var named = SourceFileName().Matches(File.ReadAllText(Path.Combine(root, "CLAUDE.md")))
            .Select(match => match.Value)
            .ToList();

        Assert.NotEmpty(named);
        Assert.All(named, name => Assert.Contains(name, existing));
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;

    [GeneratedRegex(@"\b\w[\w.]*\.(cs|axaml)\b")]
    private static partial Regex SourceFileName();
}
