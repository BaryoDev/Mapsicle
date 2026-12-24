using System.Runtime.Serialization;
using Mapsicle;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Internal.Mappers;

// Where AutoMapper and Mapsicle's core decide the same, the mappers below ask the core's
// PropertyConversion. Where they differ, code being moved depends on AutoMapper's answer, so the
// rule is written here and says how it differs. CoreRuleTests runs both sides of each line.
//
// The rules that are not conversions of a value, and so live elsewhere in this package:
//
// - Which source member fills a destination member, in TypeDetails and Conventions. The core matches
//   names without case. AutoMapper also knows naming conventions, prefixes, postfixes, replacements,
//   GetX methods and extension methods, and each profile can change them.
// - Flattening, in Conventions. The core goes four levels down and through classes only, and takes the
//   longest matching prefix. AutoMapper splits the name by its naming convention and has no limit.
// - Which constructor is called and what fills it, in TypeMapConfiguration. The core reads its own
//   attributes on the matching property. AutoMapper takes the longest constructor whose parameters
//   all have a source. What an omitted optional argument gets is the core's rule and is asked there.
// - Items of a collection, in CollectionMapper. The core leaves a collection unmapped when its items
//   do not convert. AutoMapper throws, and adds to any type with an Add of ICollection.
// - What the items of a collection are, in TypeExtensions. For a type that is several IEnumerable at
//   once, the core takes the first one reflection lists and AutoMapper the last.
// - A null source, in ValueMapping. The core gives the default. AutoMapper keeps or empties what is
//   already there, or creates an empty value, as the profile and the member say.

/// <summary>
/// Any value to string, in the current culture. The core formats numbers and dates in the invariant
/// culture. Enums and values without a format of their own are the core's rule, after the names
/// EnumMember gives, which the core does not read.
/// </summary>
public sealed class ToStringMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.DestinationType == typeof(string);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var type = sourceExpression.Type;
        if (type.IsEnum)
        {
            return EnumMemberNames.ToName(sourceExpression, PropertyConversion.BuildToString(sourceExpression, type));
        }
        return type.IsValueType && !typeof(IFormattable).IsAssignableFrom(type)
            ? PropertyConversion.BuildToString(sourceExpression, type)
            : Call(sourceExpression, ExpressionTools.ObjectToString);
    }
}

/// <summary>
/// Any primitive, string or decimal to any other. A number going where every value fits is the core's
/// rule. The core leaves every other pair unmapped. This uses System.Convert, which rounds a double
/// going to an int, reads text in the current culture, and throws when the value does not fit.
/// </summary>
public sealed class ConvertMapper : IObjectMapper
{
    public static bool IsPrimitive(Type type) => type.IsPrimitive || type == typeof(string) || type == typeof(decimal);

    public bool IsMatch(TypePair types) => (types.SourceType == typeof(string) && types.DestinationType == typeof(DateTime))
        || (IsPrimitive(types.SourceType) && IsPrimitive(types.DestinationType));

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var (from, to) = (sourceExpression.Type, destExpression.Type);
        // The core widens a char to a double. System.Convert refuses, and so did the code being moved.
        var widened = from == typeof(char) ? null : PropertyConversion.TryBuildNumericWidening(sourceExpression, from, to);
        return widened ?? Call(typeof(Convert).GetMethod("To" + to.Name, [from]), sourceExpression);
    }
}

/// <summary>
/// Text to an enum, by EnumMember name, then by member name or number, ignoring case. Empty text
/// gives zero. The core gives zero for any text that matches nothing. This throws.
/// </summary>
public sealed class StringToEnumMapper : IObjectMapper
{
    private static readonly MethodInfo ParseMethod = typeof(Enum).GetMethod(nameof(Enum.Parse), [typeof(Type), typeof(string), typeof(bool)]);

    public bool IsMatch(TypePair context) => context.SourceType == typeof(string) && context.DestinationType.IsEnum;

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var enumType = destExpression.Type;
        var parse = Call(ParseMethod, Constant(enumType), sourceExpression, Constant(true)).To(enumType);
        return Condition(Equal(Property(sourceExpression, nameof(string.Length)), Constant(0)), Default(enumType), EnumMemberNames.FromName(sourceExpression, enumType, parse));
    }
}

/// <summary>
/// One enum to another by name, then by number when no name matches. The core gives zero for a name
/// the destination does not have. When it has all of them the two agree, and the core's switch is
/// used, which neither formats nor parses the name on each call.
/// </summary>
public sealed class EnumToEnumMapper : IObjectMapper
{
    private static readonly MethodInfo TryParseMethod = typeof(Enum).GetMethods()
        .Single(method => method is { Name: nameof(Enum.TryParse), IsGenericMethodDefinition: true }
            && method.GetParameters().Take(2).Select(parameter => parameter.ParameterType).SequenceEqual([typeof(string), typeof(bool)])
            && method.GetParameters().Length == 3);

    public bool IsMatch(TypePair context) => context.IsEnumToEnum();

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var enumType = destExpression.Type;
        if (CoreAgrees(sourceExpression.Type, enumType))
        {
            return PropertyConversion.TryBuild(sourceExpression, sourceExpression.Type, enumType, (nested, _) => nested);
        }
        var parsed = Variable(enumType, "destinationEnumValue");
        var tryParse = Call(TryParseMethod.MakeGenericMethod(enumType), Call(sourceExpression, ExpressionTools.ObjectToString), Constant(true), parsed);
        return Block([parsed], Condition(tryParse, parsed, Convert(sourceExpression, enumType)));
    }

    // Not for flags, whose combinations have a name made of several, nor where two names share a value
    // or differ only by case, since which of them is used is then up to the runtime.
    private static bool CoreAgrees(Type sourceType, Type destinationType)
    {
        var names = Enum.GetNames(sourceType);
        var destinationNames = Enum.GetNames(destinationType);
        return !sourceType.IsDefined(typeof(FlagsAttribute), false)
            && Enum.GetValues(sourceType).Cast<object>().Distinct().Count() == names.Length
            && destinationNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == destinationNames.Length
            && names.All(name => destinationNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            && (Enum.GetUnderlyingType(sourceType) is var from && Enum.GetUnderlyingType(destinationType) is var to
                && (from == to || PropertyConversion.IsLosslessNumericWidening(from, to)));
    }
}

/// <summary>
/// An enum and its underlying type, either way, without checking that the number has a name. An enum
/// to an int or a long is the core's rule. The core has none for a number to an enum.
/// </summary>
public sealed class UnderlyingTypeEnumMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.IsEnumToUnderlyingType() || context.IsUnderlyingTypeToEnum();
    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        PropertyConversion.TryBuild(sourceExpression, sourceExpression.Type, destExpression.Type, (nested, _) => nested) ?? sourceExpression;
}

/// <summary>Text to Guid, TimeSpan or DateTimeOffset with the type's own Parse. The core has no such rule.</summary>
public sealed class ParseStringMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.SourceType == typeof(string)
        && (context.DestinationType == typeof(Guid) || context.DestinationType == typeof(TimeSpan) || context.DestinationType == typeof(DateTimeOffset));

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Call(destExpression.Type.GetMethod("Parse", [typeof(string)]), sourceExpression);
}

/// <summary>A value whose type can be used as it is: the same object, not a copy. The core's rule for a member.</summary>
public sealed class AssignableMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.DestinationType.IsAssignableFrom(context.SourceType);
    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        PropertyConversion.TryBuild(sourceExpression, sourceExpression.Type, destExpression.Type, (nested, _) => nested);
}

/// <summary>Calls a one parameter constructor taking the source, whatever its visibility. The core has no such rule.</summary>
public sealed class ConstructorMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => Find(context.SourceType, context.DestinationType) != null;

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var constructor = Find(sourceExpression.Type, destExpression.Type);
        return New(constructor, sourceExpression.To(constructor.FirstParameterType()));
    }

    private static ConstructorInfo Find(Type sourceType, Type destinationType) =>
        destinationType.GetConstructor(TypeExtensions.InstanceFlags, null, [sourceType], null);
}

/// <summary>
/// Calls a conversion operator either type declares. The core knows one, DateTime to DateTimeOffset,
/// and gives the same result for it.
/// </summary>
public sealed class ConversionOperatorMapper(string operatorName) : IObjectMapper
{
    private const BindingFlags InheritedStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.FlattenHierarchy;

    public bool IsMatch(TypePair context) => Find(context.SourceType, context.DestinationType) != null;

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var conversion = Find(sourceExpression.Type, destExpression.Type);
        return Call(conversion, sourceExpression.To(conversion.FirstParameterType()));
    }

    private MethodInfo Find(Type sourceType, Type destinationType) =>
        sourceType.GetMember(operatorName, MemberTypes.Method, InheritedStatic).Cast<MethodInfo>().FirstOrDefault(method => destinationType.IsAssignableFrom(method.ReturnType))
        ?? destinationType.GetMethod(operatorName, TypeExtensions.StaticFlags, null, [sourceType], null);
}

/// <summary>
/// Uses the System.ComponentModel.TypeConverter registered for either type. Versions 9 and 10 did.
/// Version 14 reports a missing map instead, so this is asked last. The core has no such rule.
/// </summary>
public sealed class TypeConverterMapper : IObjectMapper
{
    private static readonly MethodInfo ConvertMethod = ExpressionTools.Method(typeof(TypeConverterMapper), nameof(ConvertValue));

    public bool IsMatch(TypePair context) => !context.ContainsGenericParameters && FindConverter(context) != null;

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var (converter, isForSource) = FindConverter(new(sourceExpression.Type, destExpression.Type)).Value;
        return Call(ConvertMethod, Constant(converter), sourceExpression.To(typeof(object)), Constant(destExpression.Type), Constant(isForSource)).To(destExpression.Type);
    }

    private static object ConvertValue(System.ComponentModel.TypeConverter converter, object source, Type destinationType, bool isForSource) =>
        isForSource ? converter.ConvertTo(source, destinationType)
        : IsBlankForDotNet(converter, source, destinationType) ? throw new FormatException($"Blank text is not a valid value for {destinationType.Name}.")
        : converter.ConvertFrom(source);

    // The converters of .NET make 0001-01-01, midnight or an empty color of blank text, a value nobody
    // wrote. Blank text for a DateTime throws in version 14, so it does here for the others as well.
    // A converter somebody wrote decides for itself.
    private static bool IsBlankForDotNet(System.ComponentModel.TypeConverter converter, object source, Type destinationType) =>
        source is string text && string.IsNullOrWhiteSpace(text) && destinationType.IsValueType
        && converter.GetType().Assembly == typeof(System.ComponentModel.TypeConverter).Assembly;

    // Only a converter somebody declared. The one every type gets by default converts to string,
    // which has been handled long before.
    private static (System.ComponentModel.TypeConverter Converter, bool IsForSource)? FindConverter(TypePair types)
    {
        var ofSource = TypeDescriptor.GetConverter(types.SourceType);
        if (ofSource.CanConvertTo(types.DestinationType))
        {
            return (ofSource, true);
        }
        var ofDestination = TypeDescriptor.GetConverter(types.DestinationType);
        return ofDestination.CanConvertFrom(types.SourceType) ? (ofDestination, false) : null;
    }
}

/// <summary>Names given to enum members with <see cref="EnumMemberAttribute"/>.</summary>
internal static class EnumMemberNames
{
    private static readonly MethodInfo EqualsIgnoringCase = ExpressionTools.Method(typeof(EnumMemberNames), nameof(SameText));

    internal static Expression ToName(Expression value, Expression otherwise) =>
        Switch(value, otherwise, null, [.. Named(value.Type).Select(member => SwitchCase(Constant(member.Name), Constant(member.Value, value.Type)))]);

    internal static Expression FromName(Expression text, Type enumType, Expression otherwise) =>
        Switch(text, otherwise, EqualsIgnoringCase, [.. Named(enumType).Select(member => SwitchCase(Constant(member.Value, enumType), Constant(member.Name)))]);

    private static Expression Switch(Expression value, Expression otherwise, MethodInfo comparison, SwitchCase[] cases) =>
        cases.Length == 0 ? otherwise : Expression.Switch(value, otherwise, comparison, cases);

    private static IEnumerable<(string Name, object Value)> Named(Type enumType) =>
        from field in enumType.GetFields(TypeExtensions.StaticFlags)
        let name = field.GetCustomAttribute<EnumMemberAttribute>()?.Value
        where name != null
        select (name, Enum.ToObject(enumType, field.GetValue(null)));

    private static bool SameText(string first, string second) => StringComparer.OrdinalIgnoreCase.Equals(first, second);
}
