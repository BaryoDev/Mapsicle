using System.Text;

namespace AutoMapper;

/// <summary>The same pair of types was configured by more than one CreateMap call.</summary>
public class DuplicateTypeMapConfigurationException(DuplicateTypeMapConfigurationException.TypeMapConfigErrors[] errors) : Exception
{
    public TypeMapConfigErrors[] Errors { get; } = errors;

    public override string Message { get; } = Describe(errors);

    private static string Describe(TypeMapConfigErrors[] errors)
    {
        var message = new StringBuilder().AppendLine("Duplicate CreateMap calls:");
        foreach (var (types, profileNames) in errors)
        {
            message.AppendLine($"{types.SourceType.FullName} to {types.DestinationType.FullName} defined in profiles:");
            message.AppendLine(string.Join(Environment.NewLine, profileNames));
        }
        return message.AppendLine("This can cause configuration collisions and inconsistent mappings. Use a single CreateMap call per type pair.").ToString();
    }

    public readonly record struct TypeMapConfigErrors(TypePair Types, string[] ProfileNames);
}

/// <summary>The configuration cannot map every member it was asked to, or was put together wrongly.</summary>
public class AutoMapperConfigurationException : Exception
{
    public AutoMapperConfigurationException(string message) : base(message) { }
    public AutoMapperConfigurationException(string message, Exception inner) : base(message, inner) { }
    public AutoMapperConfigurationException(TypeMapConfigErrors[] errors) => Errors = errors;
    public AutoMapperConfigurationException(TypePair types) => Types = types;

    public TypeMapConfigErrors[] Errors { get; }
    public TypePair? Types { get; }
    public MemberMap MemberMap { get; set; }

    /// <summary>The destination property that cannot be mapped, when it is a property or field.</summary>
    public PropertyMap PropertyMap => MemberMap as PropertyMap;

    public readonly record struct TypeMapConfigErrors(TypeMap TypeMap, string[] UnmappedPropertyNames, bool CanConstruct);

    public override string Message => Types is { } types ? DescribeMember(types) : Errors != null ? DescribeMaps() : base.Message;

    public override string StackTrace => Errors == null ? base.StackTrace : AutoMapperMappingException.WithoutLibraryFrames(base.StackTrace);

    private string DescribeMember(TypePair types)
    {
        var destination = types.DestinationType.FullName;
        var message = new StringBuilder(
            $"The following member on {destination} cannot be mapped: \n\t{MemberMap} \nAdd a custom mapping expression, ignore, add a custom resolver, or modify the destination type {destination}.\nContext:");
        for (Exception current = this; current != null; current = current.InnerException)
        {
            if (current is AutoMapperConfigurationException { Types: { } context } error)
            {
                message.Append(error.MemberMap == null ? "\n\tMapping from type " : $"\n\tMapping to member {error.MemberMap} from ");
                message.Append($"{context.SourceType.FullName} to {context.DestinationType.FullName}");
            }
        }
        return message.Append('\n').Append(base.Message).ToString();
    }

    private string DescribeMaps()
    {
        var message = new StringBuilder(
            "\nUnmapped members were found. Review the types and members below.\nAdd a custom mapping expression, ignore, add a custom resolver, or modify the source/destination type\nFor no matching constructor, add a no-arg ctor, add optional arguments, or map all of the constructor parameters\n");
        foreach (var (typeMap, unmapped, canConstruct) in Errors)
        {
            var (source, destination) = typeMap.Types;
            var suffix = $" ({typeMap.ConfiguredMemberList} member list)";
            message.AppendLine(new string('=', source.FullName.Length + destination.FullName.Length + 5));
            message.AppendLine($"{source.Name} -> {destination.Name}{suffix}");
            message.AppendLine($"{source.FullName} -> {destination.FullName}{suffix}");
            message.AppendLine();
            if (unmapped.Length > 0)
            {
                message.AppendLine("Unmapped properties:");
                foreach (var name in unmapped)
                {
                    message.AppendLine(name);
                }
            }
            if (!canConstruct)
            {
                message.AppendLine($"No available constructor.{typeMap.CheckRecord()}");
            }
        }
        return message.ToString();
    }
}
