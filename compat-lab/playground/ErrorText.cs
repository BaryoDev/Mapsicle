using System.Reflection;
using System.Text;

namespace Mapsicle.Playground;

internal static class ErrorText
{
    private const int MaxInner = 8;

    /// <summary>
    /// The exception and the ones inside it, one per line. Written here because
    /// <see cref="Exception.ToString"/> calls itself for each inner one, and a mapper can nest them
    /// as deep as the graph that failed.
    /// </summary>
    public static string Of(Exception error)
    {
        var text = new StringBuilder();
        var count = 0;
        for (var at = error; at is not null; at = at.InnerException)
        {
            if (at is TargetInvocationException && at.InnerException is not null)
                continue;
            if (++count > MaxInner)
            {
                text.Append("\n ---> and more inside");
                break;
            }
            text.Append(count == 1 ? "" : "\n ---> ").Append(at.GetType()).Append(": ").Append(at.Message);
        }
        return text.ToString();
    }
}
