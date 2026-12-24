namespace Mapsicle.Migrate;

internal static class CommandLine
{
    private const string Help = """
        Moves a .NET codebase off AutoMapper, and off MediatR, MassTransit, FluentAssertions and
        EPPlus where the version in use charges.

        mapsicle-migrate <folder, solution or project> [options]

          --only <names>          Comma separated: automapper, mediatr, masstransit, fluentassertions, epplus
          --dry-run               Print the changes and write nothing
          --no-verify             Only edit. Do not build and do not run the tests
          --rollback-on-failure   Put every file back when a test that passed before fails after
          --allow-dirty           Work in a git tree with uncommitted changes, or outside git
          --package-version <v>   Version of the drop-in package. Default: the version of this tool
          --source <feed>         An extra package feed, as a folder or the URL of a v3 index.json
          --offline               Do not ask any feed which packages depend on the old ones
          --all                   Also move FluentAssertions 7, which is still free. AutoMapper always moves
          --report <file>         Write the report to a .json or .md file. Can be given twice

        Exit codes
          0   Done, or nothing to move
          1   The code does not build after the move, or a test that passed before does not pass
          2   The command line is wrong
          3   Uncommitted changes. Nothing was changed
          4   Something was refused. The report lists it. What could move without it has moved
          5   The code did not build before the move, or there was no passing test to compare with. Nothing was changed
          70  The tool failed
        """;

    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        try
        {
            var options = Options.Parse(args);
            if (options.Help)
            {
                output.WriteLine(Help);
                return ExitCodes.Done;
            }
            if (options.ShowVersion)
            {
                output.WriteLine(Destinations.DefaultDropInVersion);
                return ExitCodes.Done;
            }
            return await new Migration(options, output).RunAsync();
        }
        catch (UsageException problem)
        {
            error.WriteLine(problem.Message);
            error.WriteLine("Run mapsicle-migrate --help for the options.");
            return ExitCodes.Usage;
        }
        catch (Exception problem)
        {
            error.WriteLine($"mapsicle-migrate failed: {problem}");
            return ExitCodes.Failed;
        }
    }
}
