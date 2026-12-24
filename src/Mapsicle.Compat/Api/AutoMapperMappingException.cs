using System.Text;

namespace AutoMapper;

/// <summary>
/// An error raised while mapping, naming the types and the member involved. The original error is
/// the innermost <see cref="Exception.InnerException"/>.
/// </summary>
public class AutoMapperMappingException : Exception
{
    private readonly string _message;

    public AutoMapperMappingException() { }

    public AutoMapperMappingException(string message) : base(message) => _message = message;

    public AutoMapperMappingException(string message, Exception innerException) : base(message, innerException) => _message = message;

    public AutoMapperMappingException(string message, Exception innerException, TypePair types) : this(message, innerException) => Types = types;

    public AutoMapperMappingException(string message, Exception innerException, TypeMap typeMap) : this(message, innerException, typeMap.Types) => TypeMap = typeMap;

    public AutoMapperMappingException(string message, Exception innerException, MemberMap memberMap) : this(message, innerException, memberMap.TypeMap) => MemberMap = memberMap;

    public TypePair? Types { get; set; }
    public TypeMap TypeMap { get; set; }
    public MemberMap MemberMap { get; set; }

    /// <summary>The destination property being filled, when the member was a property or field.</summary>
    public PropertyMap PropertyMap => MemberMap as PropertyMap;

    internal int Labels { get; init; }

    public override string Message
    {
        get
        {
            var message = new StringBuilder(_message);
            if (Types is { SourceType: not null, DestinationType: not null } types)
            {
                AppendPair(message, "Mapping types:", types);
            }
            if (TypeMap != null)
            {
                AppendPair(message, "Type Map configuration:", TypeMap.Types);
            }
            if (MemberMap?.DestinationName != null)
            {
                message.AppendLine().AppendLine().AppendLine("Destination Member:").AppendLine(MemberMap.ToString());
            }
            return message.ToString();
        }
    }

    private static void AppendPair(StringBuilder message, string title, TypePair types) =>
        message.AppendLine().AppendLine().AppendLine(title)
            .AppendLine($"{types.SourceType.Name} -> {types.DestinationType.Name}")
            .Append($"{types.SourceType.FullName} -> {types.DestinationType.FullName}");

    /// <summary>The stack without this library's own frames, so the caller's code is what stands out.</summary>
    public override string StackTrace => WithoutLibraryFrames(base.StackTrace);

    internal static string WithoutLibraryFrames(string stackTrace) => stackTrace == null ? null : string.Join(Environment.NewLine,
        stackTrace.Split([Environment.NewLine], StringSplitOptions.None).Where(line => !line.TrimStart().StartsWith("at AutoMapper.", StringComparison.Ordinal)));
}

/// <summary>
/// The source graph is nested more deeply than the current thread's stack can follow.
/// </summary>
/// <remarks>
/// Raised before the stack runs out, because running out ends the process and cannot be caught. It
/// is never wrapped, and no result is returned, so data is not lost without the caller knowing.
/// </remarks>
public sealed class MappingTooDeepException : AutoMapperMappingException
{
    internal MappingTooDeepException(Type source, Type destination) : base(
        $"The source is nested too deeply to map on this thread's stack. Mapping stopped at {source.FullName} to {destination.FullName}, " +
        "before the stack ran out, and no result was returned. An object passed in as the destination may be partly filled. " +
        "If the depth comes from outside, reject the input. To stop at a depth you choose, call MaxDepth(n) on the map. " +
        "If the objects refer back to each other through a custom resolver, converter or constructor, call PreserveReferences() on the map. " +
        "If the depth is expected, run the map on a thread with a larger stack.")
    {
    }
}
