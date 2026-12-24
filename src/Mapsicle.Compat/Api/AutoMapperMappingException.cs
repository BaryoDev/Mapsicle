using System.Text;
using Mapsicle;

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

    /// <summary>
    /// The stack without this library's own frames, so the caller's code is what stands out, and
    /// without the middle when a deep graph made it long.
    /// </summary>
    public override string StackTrace => ReadableStack.Of(this, base.StackTrace);

#if NETSTANDARD2_0
    // .NET Framework prints its own copy of the stack here and never asks the property above.
    public override string ToString() => ReadableStack.IsLong(this)
        ? $"{GetType()}: {Message}{(InnerException == null ? "" : $" ---> {InnerException}")}{Environment.NewLine}{StackTrace}"
        : base.ToString();
#endif
}

/// <summary>
/// The source graph is nested more deeply than the current thread's stack can follow.
/// </summary>
/// <remarks>
/// Raised before the stack runs out, because running out ends the process and cannot be caught. It
/// is never wrapped, and no result is returned, so data is not lost without the caller knowing. The
/// core's own exception says the same but is an InvalidOperationException, which code written for
/// AutoMapper does not catch.
/// </remarks>
public sealed class MappingTooDeepException : AutoMapperMappingException
{
    internal MappingTooDeepException(Type source, Type destination) : base(
        GraphTooDeepException.Explain(
            $"at {source.FullName} to {destination.FullName}",
            "or call MaxDepth(n) on the map to stop at a depth you choose, or PreserveReferences() if the objects refer back to each other"))
    {
    }
}
