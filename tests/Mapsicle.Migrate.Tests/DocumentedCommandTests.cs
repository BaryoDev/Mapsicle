using System.Text.RegularExpressions;
using Xunit;

namespace Mapsicle.Migrate.Tests;

/// <summary>A newcomer copies the command from the README, so what it shows has to be what the tool takes.</summary>
public class DocumentedCommandTests
{
    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/migrating-from-automapper.md")]
    [InlineData("docs/moving-off-paid-libraries.md")]
    public async Task EveryOptionAPageNamesNextToTheCommandExists(string page)
    {
        var help = new StringWriter();
        await CommandLine.RunAsync(["--help"], help, TextWriter.Null);
        var taken = Regex.Matches(help.ToString(), @"(?m)^ +(--[a-z-]+)").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Contains("--dry-run", taken);

        var lines = Page(page).Split('\n').Where(l => l.Contains("mapsicle-migrate ") || Regex.IsMatch(l, @"^\| `--|^`--"));
        var named = lines.SelectMany(l => Regex.Matches(l, @"--[a-z][a-z-]+").Select(m => m.Value)).ToHashSet();
        Assert.Empty(named.Except(taken));
    }

    [Fact]
    public void TheReadmeShowsHowToInstallAndRunTheCommand()
    {
        Assert.Matches(@"dotnet tool install --global Mapsicle\.Migrate\nmapsicle-migrate path/to/your/repository --dry-run\nmapsicle-migrate path/to/your/repository\n", Page("README.md"));
    }

    private static string Page(string name)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "Mapsicle.sln")))
            folder = folder.Parent;
        return File.ReadAllText(Path.Combine(folder.FullName, name)).ReplaceLineEndings("\n");
    }
}
