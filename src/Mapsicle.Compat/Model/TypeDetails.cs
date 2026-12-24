using AutoMapper.Configuration.Conventions;

namespace AutoMapper.Internal;

/// <summary>The members and constructors of a type that a profile lets mapping see.</summary>
[DebuggerDisplay("{Type}")]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TypeDetails(Type type, ProfileMap config)
{
    private Dictionary<string, NamedMember> _membersByName;
    private ConstructorParameters[] _constructors;
    private MemberInfo[] _readAccessors;
    private MemberInfo[] _writeAccessors;

    public Type Type { get; } = type;
    public ProfileMap Config { get; } = config;

    /// <summary>One member per name that can be read, the most derived declaration first.</summary>
    public MemberInfo[] ReadAccessors => _readAccessors ??=
    [
        .. Properties(property => property.CanRead).GroupBy(property => property.Name).Select(sameName => sameName.First()),
        .. Fields(_ => true),
    ];

    /// <summary>
    /// One member per name that can be filled. A read only collection counts, because items can be
    /// added to it.
    /// </summary>
    public MemberInfo[] WriteAccessors => _writeAccessors ??=
    [
        .. Properties(property => property.CanWrite || property.PropertyType.IsCollection()).GroupBy(property => property.Name)
            .Select(sameName => sameName.FirstOrDefault(property => property.CanWrite && property.CanRead) ?? sameName.First()),
        .. Fields(candidate => !candidate.IsInitOnly),
    ];

    /// <summary>Constructors with parameters, longest first.</summary>
    public ConstructorParameters[] Constructors => _constructors ??=
        [.. GetConstructors(Type, Config).Where(constructor => constructor.ParametersCount > 0).OrderByDescending(constructor => constructor.ParametersCount)];

    public static IEnumerable<ConstructorParameters> GetConstructors(Type type, ProfileMap profileMap) =>
        type.GetDeclaredConstructors().Where(profileMap.ShouldUseConstructor).Select(constructor => new ConstructorParameters(constructor));

    /// <summary>The property, field, method or extension method with that name, ignoring case and recognised affixes, or null.</summary>
    public MemberInfo GetMember(string name)
    {
        _membersByName ??= FindMembers();
        return _membersByName.TryGetValue(name, out var found) ? found.Resolve() : null;
    }

    /// <summary>The name with each prefix, each postfix and each pair of them removed.</summary>
    public static string[] PossibleNames(string memberName, List<string> prefixes, List<string> postfixes)
    {
        if (prefixes.Count == 0 && postfixes.Count == 0)
        {
            return [];
        }
        var names = new List<string>();
        foreach (var prefix in prefixes)
        {
            if (memberName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = memberName.Substring(prefix.Length);
                names.Add(name);
                AddWithoutPostfix(name);
            }
        }
        AddWithoutPostfix(memberName);
        return [.. names];

        void AddWithoutPostfix(string name) => names.AddRange(postfixes
            .Where(postfix => name.EndsWith(postfix, StringComparison.OrdinalIgnoreCase))
            .Select(postfix => name.Substring(0, name.Length - postfix.Length)));
    }

    private Dictionary<string, NamedMember> FindMembers()
    {
        var members = new Dictionary<string, NamedMember>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in ReadAccessors)
        {
            Add(new(member));
        }
        if (Config.MethodMappingEnabled)
        {
            foreach (var method in Type.GetMethods(BindingFlags.Instance | BindingFlags.Public).Where(IsReadable))
            {
                Add(new(method));
            }
            var extensions = Config.SourceExtensionMethods.Where(method => !members.ContainsKey(method.Name) && Config.ShouldMapMethod(method)).ToArray();
            foreach (var extension in ExtensionsOf(extensions))
            {
                Add(extension);
            }
        }
        foreach (var member in ReadAccessors)
        {
            if (member.GetCustomAttribute<MapToAttribute>() is { } mapTo)
            {
                members.AddIfMissing(mapTo.MatchingName, new(member));
            }
        }
        return members;

        bool IsReadable(MethodInfo method) => method.DeclaringType != typeof(object) && method.ReturnType != typeof(void) && !method.IsGenericMethodDefinition
            && !members.ContainsKey(method.Name) && Config.ShouldMapMethod(method) && method.GetParameters().Length == 0;

        void Add(NamedMember member)
        {
            var name = member.Member.Name;
            members.AddIfMissing(name, member);
            foreach (var possibleName in PossibleNames(name, Config.Prefixes, Config.Postfixes))
            {
                members.AddIfMissing(possibleName, member);
            }
        }
    }

    private IEnumerable<NamedMember> ExtensionsOf(MethodInfo[] extensions)
    {
        foreach (var method in extensions)
        {
            if (!method.ContainsGenericParameters && method.FirstParameterType().IsAssignableFrom(Type))
            {
                yield return new(method);
            }
        }
        var interfaces = Type.GetInterfaces().Where(type => type.IsGenericType);
        if (Type.IsInterface && Type.IsGenericType)
        {
            interfaces = interfaces.Prepend(Type);
        }
        var byDefinition = new Dictionary<Type, Type>();
        foreach (var @interface in interfaces)
        {
            byDefinition.AddIfMissing(@interface.GetGenericTypeDefinition(), @interface);
        }
        foreach (var method in extensions)
        {
            var target = method.FirstParameterType();
            if (target.IsInterface && target.ContainsGenericParameters && byDefinition.TryGetValue(target.GetGenericTypeDefinition(), out var @interface))
            {
                yield return new(method, @interface);
            }
        }
    }

    // A generic extension method is closed only when its name is asked for, since most never are.
    private sealed class NamedMember(MemberInfo member, Type genericInterface = null)
    {
        private MemberInfo _resolved = genericInterface == null ? member : null;
        private bool _closed = genericInterface == null;

        public MemberInfo Member { get; } = member;

        public MemberInfo Resolve()
        {
            if (!_closed)
            {
                try
                {
                    _resolved = ((MethodInfo)Member).MakeGenericMethod(genericInterface.GenericTypeArguments);
                }
                catch (ArgumentException)
                {
                    // The element type breaks a constraint of the method, so it is not a member of this type.
                    _resolved = null;
                }
                _closed = true;
            }
            return _resolved;
        }
    }

    private IEnumerable<Type> Levels() => Type.IsInterface ? Type.GetInterfaces().Prepend(Type) : Type.GetTypeInheritance();

    private IEnumerable<PropertyInfo> Properties(Func<PropertyInfo, bool> usable) => Levels()
        .SelectMany(level => level.GetProperties(TypeExtensions.InstanceFlags))
        .Where(property => usable(property) && Config.ShouldMapProperty(property));

    private IEnumerable<FieldInfo> Fields(Func<FieldInfo, bool> usable) => !Config.FieldMappingEnabled ? [] : Levels()
        .SelectMany(level => level.GetFields(TypeExtensions.InstanceFlags))
        .Where(field => usable(field) && Config.ShouldMapField(field));
}

public readonly record struct ConstructorParameters(ConstructorInfo Constructor, ParameterInfo[] Parameters)
{
    public ConstructorParameters(ConstructorInfo constructor) : this(constructor, constructor.GetParameters()) { }

    public int ParametersCount => Parameters.Length;
    public bool AllParametersOptional() => Array.TrueForAll(Parameters, parameter => parameter.IsOptional);
}
