using System.Runtime.CompilerServices;
using Mapsicle;

namespace AutoMapper.Execution;

/// <summary>
/// Decides which failures are labelled with the member being mapped, and which pass through.
/// </summary>
/// <remarks>
/// A plan names the member that failed by catching the error and throwing another one around it. The
/// runtime keeps the stack of the first throw until the second is handled, so doing that at every
/// level of a deep graph uses several kilobytes a level: measured on .NET 10, an error a thousand
/// levels down ended the process on an 8 MB stack. These tests run as exception filters, before
/// anything unwinds, so an error that is not to be wrapped costs nothing on the way out.
/// </remarks>
internal static class MappingFailures
{
    /// <summary>
    /// How many members deep an error is labelled. The innermost ones are kept, because they say
    /// where it went wrong.
    /// </summary>
    internal const int MaxLabels = 32;

    internal static readonly MethodInfo ShouldLabelMethod = ExpressionTools.Method(typeof(MappingFailures), nameof(ShouldLabel));
    internal static readonly MethodInfo LabelMemberMethod = ExpressionTools.Method(typeof(MappingFailures), nameof(LabelMember));
    internal static readonly MethodInfo LabelTypesMethod = ExpressionTools.Method(typeof(MappingFailures), nameof(LabelTypes));
    internal static readonly MethodInfo MissingMapMethod = ExpressionTools.Method(typeof(MappingFailures), nameof(MissingMap));

    /// <param name="error">The error passing through.</param>
    /// <param name="step">Which member was being mapped, or zero outside any member.</param>
    internal static bool ShouldLabel(Exception error, int step) =>
        step > 0 && !IsTooDeep(error) && Labels(error) < MaxLabels && StackRoom.Exists();

    /// <summary>
    /// A graph too deep for the stack, which is never labelled. The second is the core's, from a
    /// Mapsicle call inside a resolver or a converter.
    /// </summary>
    internal static bool IsTooDeep(Exception error) => error is MappingTooDeepException or GraphTooDeepException;

    internal static AutoMapperMappingException LabelMember(Exception error, MemberMap[] members, int step) =>
        new("Error mapping types.", error, members[step - 1]) { Labels = Labels(error) + 1 };

    internal static AutoMapperMappingException LabelTypes(Exception error, MapRequest request) =>
        new("Error mapping types.", error, request.RuntimeTypes) { MemberMap = request.MemberMap, Labels = Labels(error) + 1 };

    internal static AutoMapperMappingException MissingMap(MapRequest request) =>
        new("Missing type map configuration or unsupported mapping.", null, request.RuntimeTypes) { MemberMap = request.MemberMap };

    private static int Labels(Exception error) => error is AutoMapperMappingException labelled ? labelled.Labels : 0;
}

/// <summary>The stack test, taken from Mapsicle's core so both libraries stop at the same place.</summary>
internal static class StackRoom
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Exists() => Mapsicle.Mapper.HasStackHeadroom();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Ensure(Type source, Type destination)
    {
        if (!Exists())
        {
            throw new MappingTooDeepException(source, destination);
        }
    }

    // Not put back when a map throws, which would take a try block in every level. A count left
    // too high only moves the levels that end a stretch.
    [ThreadStatic]
    private static uint _level;

    /// <summary>
    /// Counts one more level, and says whether the too deep error is to be thrown afresh from it.
    /// </summary>
    /// <remarks>
    /// On .NET 6 and 8 the time a throw takes grows with the square of the compiled plans it goes
    /// past: a second for a graph too deep for an 8 MB stack, in one throw.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool EnterLevel() => unchecked(++_level) % Mapsicle.Mapper.LevelsPerThrow == 0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void LeaveLevel() => _level = unchecked(_level - 1);
}
