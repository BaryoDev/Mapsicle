using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Mapsicle
{
    /// <summary>
    /// The single decision about which source property fills a destination member.
    /// </summary>
    /// <remarks>
    /// PropertyConversion states how one property converts to another. This states which two
    /// properties are being asked about in the first place, and it exists for the same reason: the
    /// four lines that skip <c>[IgnoreMap]</c>, read <c>[MapFrom]</c> and look the source up were
    /// written out once per entry point, and the copies drifted.
    ///
    /// They had already drifted twice by 2.0.0. In-place <c>Map</c> resolved its own bindings and so
    /// never received the conversion cascade, which is why it silently skipped every widening, enum
    /// and nullable conversion that <c>MapTo</c> performed. And the strongly-typed path matched only
    /// the name given by <c>[MapFrom]</c>, with no fallback to the destination member's own name,
    /// so <c>[MapFrom("DoesNotExist")]</c> on a property called <c>Name</c> mapped the value through
    /// <c>MapTo&lt;T&gt;(object)</c> and returned null through <c>MapTo&lt;TSource, TDest&gt;()</c>.
    /// Same two types, two answers, decided by which overload the caller reached for.
    ///
    /// Nothing here runs per call. It runs once, while a mapper is being compiled.
    /// </remarks>
    internal static class MemberResolution
    {
        /// <summary>
        /// Finds the source property for <paramref name="destProp"/>, or reports that the member is
        /// not to be mapped at all.
        /// </summary>
        /// <returns>
        /// False when <c>[IgnoreMap]</c> means the member must be left alone. True otherwise, with
        /// <paramref name="sourceProp"/> set to the match, or null when there is none and the caller
        /// should try flattening.
        /// </returns>
        internal static bool TryResolveSource(
            PropertyInfo destProp,
            PropertyInfo[] sourceProps,
            out PropertyInfo? sourceProp)
        {
            sourceProp = null;

            if (destProp.GetCustomAttribute<IgnoreMapAttribute>() != null)
            {
                return false;
            }

            var mapFrom = destProp.GetCustomAttribute<MapFromAttribute>();
            var primaryName = mapFrom?.SourcePropertyName ?? destProp.Name;

            sourceProp = FindSourceProperty(sourceProps, primaryName, destProp.Name);
            return true;
        }

        /// <summary>
        /// The named source property, preferring <paramref name="primaryName"/> and falling back to
        /// <paramref name="fallbackName"/>.
        /// </summary>
        /// <remarks>
        /// One pass rather than two LINQ scans, and no closure, because this runs for every
        /// destination member of every type pair the process ever maps. The fallback is what makes
        /// a <c>[MapFrom]</c> naming a property that does not exist degrade to ordinary convention
        /// matching instead of silently leaving the member unmapped.
        /// </remarks>
        internal static PropertyInfo? FindSourceProperty(
            PropertyInfo[] sourceProps,
            string primaryName,
            string fallbackName)
        {
            PropertyInfo? fallbackMatch = null;

            for (int i = 0; i < sourceProps.Length; i++)
            {
                var prop = sourceProps[i];

                if (prop.Name.Equals(primaryName, StringComparison.OrdinalIgnoreCase))
                {
                    return prop;
                }

                if (fallbackMatch is null && prop.Name.Equals(fallbackName, StringComparison.OrdinalIgnoreCase))
                {
                    fallbackMatch = prop;
                }
            }

            return fallbackMatch;
        }

        /// <summary>
        /// What the mapper does with each parameter of a constructor, in parameter order.
        /// </summary>
        /// <remarks>
        /// The constructor paths matched a parameter to a source member by name and never asked
        /// here, so <c>record Account(string Name, [property: IgnoreMap] bool IsAdmin)</c> received
        /// IsAdmin from the source on every entry point, while the same member behind a setter was
        /// left alone. <c>[MapFrom]</c> on such a member was lost the same way, so a record read
        /// IsAdmin where a class with the same attribute read Verified.
        ///
        /// A parameter belongs to the property of the same name, compared without case as the
        /// constructor paths compare it. That is the whole of what can be known: a constructor
        /// that takes <c>admin</c> and writes it to IsAdmin is not seen, because the body is not
        /// read. For <c>[IgnoreMap]</c> a property that is not public counts too, on the type or
        /// on a base: nothing else maps it, but the constructor reaches it and the attribute on it
        /// says the same thing.
        /// </remarks>
#if !NETSTANDARD2_0
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "Every caller sits behind DynamicCodeGuard, which refuses under NativeAOT before a constructor is looked at. With IL trimming alone, a property that keeps an accessor keeps its attributes.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "Every caller sits behind DynamicCodeGuard, which refuses under NativeAOT before a constructor is looked at. With IL trimming alone, a property that keeps an accessor keeps its attributes.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2072",
            Justification = "Only a value type is created, and a value type with no constructor to call is zeroed.")]
#endif
        internal static ConstructorParameterRule[] ResolveConstructor(ConstructorInfo constructor)
        {
            var parameters = constructor.GetParameters();
            var rules = new ConstructorParameterRule[parameters.Length];
            if (parameters.Length == 0) return rules;

            // DeclaredOnly on each level, because asking the derived type alone leaves out the
            // private properties of its bases.
            var properties = new List<PropertyInfo>();
            for (var type = constructor.DeclaringType; type != null && type != typeof(object); type = type.BaseType)
            {
                properties.AddRange(type.GetProperties(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly));
            }

            for (int i = 0; i < parameters.Length; i++)
            {
                var name = parameters[i].Name ?? string.Empty;
                var ignored = false;
                PropertyInfo? mapped = null;

                for (int j = 0; j < properties.Count; j++)
                {
                    var property = properties[j];
                    if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (property.GetIndexParameters().Length != 0) continue;

                    if (property.GetCustomAttribute<IgnoreMapAttribute>() != null) ignored = true;

                    // The property the setter path would ask for its source: a public one, and
                    // the exact spelling ahead of a twin that differs only by case.
                    var isPublic = property.GetGetMethod() != null || property.GetSetMethod() != null;
                    if (isPublic && (mapped is null || (property.Name == name && mapped.Name != name)))
                    {
                        mapped = property;
                    }
                }

                var sourceName = mapped?.GetCustomAttribute<MapFromAttribute>()?.SourcePropertyName ?? name;
                if (!ignored)
                {
                    rules[i] = new ConstructorParameterRule(false, sourceName, null, null);
                    continue;
                }

                var declared = DeclaredDefault(parameters[i]);
                var parameterType = parameters[i].ParameterType;
                var omitted = declared is null && parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null
                    ? ZeroOf(parameterType)
                    : declared;

                rules[i] = new ConstructorParameterRule(true, sourceName, declared, omitted);
            }

            return rules;
        }

        /// <summary>
        /// The argument for a constructor parameter the mapper must not fill: the default the
        /// parameter declares, otherwise the default of its type.
        /// </summary>
        /// <remarks>
        /// That is what the constructor receives when a caller leaves the argument out, which is
        /// the nearest a constructor comes to a setter that was never called. The default of the
        /// type alone would turn an ignored <c>bool Locked = true</c> into false.
        /// </remarks>
        internal static Expression OmittedArgument(ParameterInfo parameter, ConstructorParameterRule rule) =>
            rule.DeclaredDefault is null
                ? Expression.Default(parameter.ParameterType)
                : Expression.Constant(rule.DeclaredDefault, parameter.ParameterType);

        /// <summary>The boxed default of a value type, with no constructor called.</summary>
        /// <remarks>
        /// <c>Activator.CreateInstance</c> runs a parameterless constructor a struct declares. The
        /// dictionary entry point then passed what that constructor set where the compiled ones
        /// pass <c>default</c>, and a constructor that throws failed the plan of a compiled pair
        /// that never calls it.
        /// </remarks>
        internal static object ZeroOf(Type valueType) =>
#if NETSTANDARD2_0
            System.Runtime.Serialization.FormatterServices.GetUninitializedObject(valueType);
#else
            System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(valueType);
#endif

        /// <summary>The default value a parameter declares, or null when it declares none.</summary>
        internal static object? DeclaredDefault(ParameterInfo parameter)
        {
            if (!parameter.HasDefaultValue) return null;

            var value = parameter.DefaultValue;
            if (value is null) return null;

            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            if (type.IsInstanceOfType(value)) return value;

            // Reflection reports some defaults in a type other than the parameter's: an enum as
            // its integer, nint and nuint as Int32 and UInt32, and [DefaultParameterValue(5)] on a
            // long or a decimal as Int32. Left as they came, those could not be handed to the
            // constructor and the declared default was lost. The compiler takes only a value that
            // widens to the parameter's type, and Convert widens all of those but a char to a
            // float or a double.
            if (value is char symbol) value = (int)symbol;

            if (type.IsEnum) return Enum.ToObject(type, value);
            if (type == typeof(IntPtr)) return new IntPtr(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            if (type == typeof(UIntPtr)) return new UIntPtr(Convert.ToUInt64(value, CultureInfo.InvariantCulture));
            if (type.IsPrimitive && value is IConvertible) return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
            if (type == typeof(decimal) && value is IConvertible) return Convert.ToDecimal(value, CultureInfo.InvariantCulture);

            return null;
        }
    }

    /// <summary>The decision for one constructor parameter.</summary>
    internal readonly struct ConstructorParameterRule
    {
        internal ConstructorParameterRule(bool ignored, string sourceName, object? declaredDefault, object? omitted)
        {
            Ignored = ignored;
            SourceName = sourceName;
            DeclaredDefault = declaredDefault;
            Omitted = omitted;
        }

        /// <summary>The property of the same name carries <c>[IgnoreMap]</c>.</summary>
        internal bool Ignored { get; }

        /// <summary>
        /// The source member to read: the <c>[MapFrom]</c> name of the property of the same name,
        /// otherwise the parameter's own name.
        /// </summary>
        internal string SourceName { get; }

        /// <summary>For an ignored parameter, the default it declares, or null when it declares none.</summary>
        internal object? DeclaredDefault { get; }

        /// <summary>
        /// For an ignored parameter, the argument to pass as it stands: the declared default,
        /// otherwise the default of the type, boxed once here so that an entry point with no
        /// compiled plan does not box it again on every call.
        /// </summary>
        internal object? Omitted { get; }
    }
}
