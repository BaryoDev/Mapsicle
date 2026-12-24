namespace Mapsicle.Migrate;

/// <summary>What the command returns. Scripts read these, so a number never changes its meaning.</summary>
internal static class ExitCodes
{
    /// <summary>Everything that was found and had to move has moved, or there was nothing to move.</summary>
    public const int Done = 0;

    /// <summary>After the move the code does not build, or a test that passed before does not pass.</summary>
    public const int BehaviourChanged = 1;

    /// <summary>The command line is wrong. Nothing was changed.</summary>
    public const int Usage = 2;

    /// <summary>The git tree has uncommitted changes, or there is no git tree. Nothing was changed.</summary>
    public const int DirtyTree = 3;

    /// <summary>Something was refused. What could move without it has moved, and the report lists the rest.</summary>
    public const int Refused = 4;

    /// <summary>The code did not build before the move, or no test ran, so there was nothing to compare with. Nothing was changed.</summary>
    public const int NoBaseline = 5;

    /// <summary>The tool itself failed. Any file it had already written was put back.</summary>
    public const int Failed = 70;
}
