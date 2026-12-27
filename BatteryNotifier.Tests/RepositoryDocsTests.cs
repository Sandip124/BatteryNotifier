using System.Text.RegularExpressions;

namespace BatteryNotifier.Tests;

public partial class RepositoryDocsTests
{
    [Fact]
    public void ClaudeMd_NamesOnlyCodeThatExists()
    {
        var named = CodeName().Matches(File.ReadAllText(Path.Combine(RepositoryRoot.Path, "CLAUDE.md")));

        Assert.NotEmpty(named);
        Assert.All(named, name => Assert.True(Exists(name.Groups["type"].Value, name.Groups["member"].Value),
            $"CLAUDE.md names {name.Value}, which does not exist."));
    }

    private static bool Exists(string type, string member) =>
        Directory.EnumerateDirectories(RepositoryRoot.Path, "BatteryNotifier.*")
            .SelectMany(project => Directory.EnumerateFiles(project, $"{type}.*cs", SearchOption.AllDirectories))
            .Any(file => Regex.IsMatch(File.ReadAllText(file), $@"\b{member}\b"));

    [GeneratedRegex(@"`(?<type>[A-Z][A-Za-z]+)(\.(?<member>[A-Z][A-Za-z]+))?`")]
    private static partial Regex CodeName();
}
