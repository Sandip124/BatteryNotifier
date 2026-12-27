using System.Text.RegularExpressions;

namespace BatteryNotifier.Tests;

public partial class RepositoryDocsTests
{
    [Fact]
    public void ClaudeMd_NamesOnlySourceFilesThatExist()
    {
        var existing = Directory.EnumerateDirectories(RepositoryRoot.Path, "BatteryNotifier.*")
            .SelectMany(project => Directory.EnumerateFiles(project, "*", SearchOption.AllDirectories))
            .Select(Path.GetFileName)
            .ToHashSet();
        var named = SourceFileName().Matches(File.ReadAllText(Path.Combine(RepositoryRoot.Path, "CLAUDE.md")))
            .Select(match => match.Value)
            .ToList();

        Assert.NotEmpty(named);
        Assert.All(named, name => Assert.Contains(name, existing));
    }

    [GeneratedRegex(@"\b\w[\w.]*\.(cs|axaml)\b")]
    private static partial Regex SourceFileName();
}
