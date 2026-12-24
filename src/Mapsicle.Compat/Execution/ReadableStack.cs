namespace AutoMapper.Execution;

/// <summary>Prints the stack of a mapping error for a person to read.</summary>
/// <remarks>
/// A deep graph puts a few frames on the stack for every level. Printed in full, that was up to a
/// million characters for one error on an 8 MB stack, all of it the same few lines.
/// </remarks>
internal static class ReadableStack
{
    /// <summary>How many frames are printed in full, and how many are kept at each end of more.</summary>
    private const int MaxFrames = 200;
    private const int KeptAtEachEnd = 20;

    internal static bool IsLong(Exception error) => new StackTrace(error, fNeedFileInfo: false).FrameCount > MaxFrames;

    internal static string Of(Exception error, string stackTrace)
    {
        if (stackTrace == null)
        {
            return null;
        }
        var lines = stackTrace.Split([Environment.NewLine], StringSplitOptions.None);
        var shown = lines.Where(line => !line.TrimStart().StartsWith("at AutoMapper.", StringComparison.Ordinal)).ToArray();
        if (lines.Length <= MaxFrames || shown.Length <= 2 * KeptAtEachEnd)
        {
            return string.Join(Environment.NewLine, shown);
        }
        return string.Join(Environment.NewLine,
            [.. shown.Take(KeptAtEachEnd), $"   ... {shown.Length - 2 * KeptAtEachEnd:N0} frames left out ...", .. shown.Skip(shown.Length - KeptAtEachEnd)]);
    }
}
