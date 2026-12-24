using System.Diagnostics;

/// <summary>
/// Counts the stack frames an exception goes past on its way out of a deep graph.
/// </summary>
/// <remarks>
/// Measured in frames and not in time, because a shared machine's clock proves nothing. On .NET 6
/// and 8 the runtime takes time that grows with the square of the compiled map frames one throw
/// goes past, so the longest stretch between two throws says how long the error takes to arrive.
/// </remarks>
internal static class ThrowLength
{
    /// <returns>The error, the frames below the caller at the first throw, and the most that one throw went past.</returns>
    internal static (Exception? Error, int All, int Longest) Of(Action work)
    {
        var depths = new List<int>();
        var thread = Environment.CurrentManagedThreadId;
        void Thrown(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
        {
            if (Environment.CurrentManagedThreadId == thread) depths.Add(new StackTrace(fNeedFileInfo: false).FrameCount);
        }

        Exception? error = null;
        var here = new StackTrace(fNeedFileInfo: false).FrameCount;
        AppDomain.CurrentDomain.FirstChanceException += Thrown;
        try
        {
            work();
        }
        catch (Exception caught)
        {
            error = caught;
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Thrown;
        }

        depths.Add(here);
        var longest = 0;
        for (var i = 1; i < depths.Count; i++) longest = Math.Max(longest, depths[i - 1] - depths[i]);
        return (error, depths[0] - here, longest);
    }
}
