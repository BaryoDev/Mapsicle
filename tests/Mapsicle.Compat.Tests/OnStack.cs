using System.Runtime.ExceptionServices;

namespace Mapsicle.Compat.Tests;

/// <summary>Runs code on a thread with a stack of a chosen size and passes on what it threw.</summary>
internal static class OnStack
{
    internal const int Small = 256 * 1024;
    internal const int Default = 0;
    internal const int Big = 1024 * 1024 * 1024;

    internal static T Run<T>(int stackBytes, Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
            catch (Exception exception)
            {
                error = ExceptionDispatchInfo.Capture(exception);
            }
        }, stackBytes);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }
}
