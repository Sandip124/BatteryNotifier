using System.Text.RegularExpressions;

namespace BatteryNotifier.Tests;

public partial class CommentRuleTests
{
    private const string Rule =
        "A comment may only explain something another system forces on us. Rename or extract code until the rest " +
        "is obvious. If another system is the reason, start with its name, such as \"// Linux: ...\", and use at most " +
        "3 lines. Allowed names: Windows, macOS, Linux, Avalonia, .NET, NAudio, GitHub, WAV, and Compat for old files.";

    [GeneratedRegex(@"^\s*(//|<!--) (Windows|macOS|Linux|Avalonia|\.NET|NAudio|GitHub|WAV|Compat): \S")]
    private static partial Regex NamesAnotherSystem();

    [GeneratedRegex(@"(^|\s)(//|/\*|<!--)")]
    private static partial Regex Comment();

    [GeneratedRegex(@"^\s*//")]
    private static partial Regex WholeLineComment();

    [GeneratedRegex(@"#pragma warning disable|SuppressMessage\((?!.*Justification = ""\w)")]
    private static partial Regex UnexplainedSuppression();

    [Fact]
    public void Source_HasOnlyAllowedComments()
    {
        var problems = SourceFiles().SelectMany(file => Problems(File.ReadAllLines(file))
            .Select(line => $"{Path.GetRelativePath(RepositoryRoot.Path, file)}:{line}")).ToList();

        Assert.True(problems.Count == 0, $"{Rule}\n{string.Join('\n', problems)}");
    }

    [Theory]
    [InlineData("// Update the icon")]
    [InlineData("/// <summary>Updates the icon.</summary>")]
    [InlineData("// ── Icons ──")]
    [InlineData("var x = 1; // one")]
    [InlineData("var x = 1; // Linux: one")]
    [InlineData("/* old code */")]
    [InlineData("<!-- Header -->")]
    [InlineData("// Linux: a\n// b\n// c\n// d")]
    [InlineData("#pragma warning disable CA1031")]
    [InlineData("[SuppressMessage(\"Usage\", \"CA2213\")]")]
    public void Problems_FindsForbiddenComments(string source) =>
        Assert.NotEmpty(Problems(source.Split('\n')));

    [Theory]
    [InlineData("// Linux: a\n// b\n// c")]
    [InlineData("    <!-- Avalonia: a -->")]
    [InlineData("var url = \"https://example.com\";")]
    [InlineData("[SuppressMessage(\"Usage\", \"CA2213\", Justification = \"Shared.\")]")]
    public void Problems_AcceptsTheRest(string source) =>
        Assert.Empty(Problems(source.Split('\n')));

    private static IEnumerable<int> Problems(string[] lines)
    {
        var commentLines = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var continuesComment = commentLines is > 0 and < 3 && WholeLineComment().IsMatch(lines[i])
                && !lines[i].Contains("///", StringComparison.Ordinal);
            commentLines = WholeLineComment().IsMatch(lines[i]) ? commentLines + 1 : 0;

            if (UnexplainedSuppression().IsMatch(lines[i])
                || (Comment().IsMatch(lines[i]) && !continuesComment && !(commentLines <= 1 && NamesAnotherSystem().IsMatch(lines[i]))))
                yield return i + 1;
        }
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(RepositoryRoot.Path, "*.*", SearchOption.AllDirectories)
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".axaml", StringComparison.Ordinal))
            .Where(file => !Path.GetRelativePath(RepositoryRoot.Path, file).Split(Path.DirectorySeparatorChar)
                .Any(folder => folder is "obj" or "bin" or "publish"))
            .Where(file => Path.GetFileName(file) != $"{nameof(CommentRuleTests)}.cs");
}
