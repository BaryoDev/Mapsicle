using System.Collections;
using System.Reflection;

namespace MappingProbe;

/// <summary>
/// AutoMapper or the drop-in, whichever the project was built with, reached by name. Versions 9 to 14 are not
/// binary compatible with each other, so nothing here is compiled against one of them.
/// </summary>
static class Library
{
    const BindingFlags Anything = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static Assembly _assembly;
    static object _mapper, _configuration;

    public static Type ConfigurationExpression, Profile, AutoMap;
    static Type _configurationClass, _mapperFace, _configurationFace, _projections;

    public static string Description { get; private set; }

    public static bool IsPartOfMapper(Type type) => type.Assembly == _assembly || (type.Assembly.GetName().Name ?? "").StartsWith("AutoMapper", StringComparison.Ordinal);

    public static bool IsMapper(Type type) => type == _mapperFace || type == _configurationFace;

    public static void Load()
    {
        foreach (var name in new[] { "Mapsicle.Compat", "AutoMapper" })
        {
            try { _assembly = Assembly.Load(name); break; }
            catch (FileNotFoundException) { }
        }
        if (_assembly is null) throw new InvalidOperationException("neither AutoMapper nor the drop-in is in the project's output");
        Description = _assembly.GetName().Name + " " + (_assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? _assembly.GetName().Version.ToString());
        Type Get(string name) => _assembly.GetType(name, true);
        ConfigurationExpression = Get("AutoMapper.IMapperConfigurationExpression");
        Profile = Get("AutoMapper.Profile");
        AutoMap = Get("AutoMapper.AutoMapAttribute");
        _configurationClass = Get("AutoMapper.MapperConfiguration");
        _mapperFace = Get("AutoMapper.IMapper");
        _configurationFace = Get("AutoMapper.IConfigurationProvider");
        _projections = Get("AutoMapper.QueryableExtensions.Extensions");
    }

    public static Assembly Resolve(string name) =>
        name is "AutoMapper" or "Mapsicle.Compat" ? _assembly
        : AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == name) ?? Assembly.Load(new AssemblyName(name));

    public static Type Read(string written) =>
        Type.GetType(written, name => Resolve(name.Name), (assembly, name, _) => (assembly ?? typeof(object).Assembly).GetType(name, true), true);

    static object Call(object target, MethodInfo method, params object[] arguments) =>
        method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);

    static IEnumerable<MethodInfo> Methods(Type face, string name) => face.GetInterfaces().Prepend(face).SelectMany(f => f.GetMethods()).Where(m => m.Name == name);

    static MethodInfo Method(Type face, string name, params Type[] parameters) =>
        Methods(face, name).FirstOrDefault(m => !m.IsGenericMethod && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters))
        ?? throw new MissingMethodException(face.FullName, name);

    static void Relay(Action<object> configure, object expression) => configure(expression);

    /// <summary>Builds a configuration the way an application does, through the delegate constructor.</summary>
    public static object Build(Action<object> configure)
    {
        _mapper = _configuration = null;
        var action = Delegate.CreateDelegate(typeof(Action<>).MakeGenericType(ConfigurationExpression), (Action<object>)(expression =>
        {
            Call(expression, Method(ConfigurationExpression, "ConstructServicesUsing", typeof(Func<Type, object>)), (Func<Type, object>)Service);
            configure(expression);
        }), typeof(Library).GetMethod(nameof(Relay), BindingFlags.Static | BindingFlags.NonPublic));
        var constructor = _configurationClass.GetConstructor(new[] { action.GetType() }) ?? throw new MissingMethodException(_configurationClass.FullName, ".ctor");
        _configuration = constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, new object[] { action }, null);
        _mapper = Call(_configuration, Method(_configurationClass, "CreateMapper"));
        return _configuration;
    }

    public static void AddProfile(object expression, object profile) => Call(expression, Method(ConfigurationExpression, "AddProfile", Profile), profile);

    public static void Scan(object expression, Assembly[] assemblies) =>
        Call(expression, Method(ConfigurationExpression, "AddMaps", typeof(Assembly[])), new object[] { assemblies });

    public static string Settings(object expression) => string.Join("; ", new[] { "AllowNullCollections", "AllowNullDestinationValues", "SourceMemberNamingConvention", "DestinationMemberNamingConvention" }
        .Select(name => expression.GetType().GetProperty(name, Anything)?.GetValue(expression) is { } value ? name + "=" + value : name));

    public static void Validate() => Call(_configuration, Method(_configurationFace, "AssertConfigurationIsValid"));

    public static object Map(object source, Type from, Type to) => Call(_mapper, Method(_mapperFace, "Map", typeof(object), typeof(Type), typeof(Type)), source, from, to);

    public static object Map(object source, object destination, Type from, Type to) =>
        Call(_mapper, Method(_mapperFace, "Map", typeof(object), typeof(object), typeof(Type), typeof(Type)), source, destination, from, to);

    static void AddItems(Dictionary<string, object> items, object options)
    {
        var target = (IDictionary<string, object>)options.GetType().GetInterfaces().Prepend(options.GetType()).Select(t => t.GetProperty("Items")).First(p => p != null).GetValue(options);
        foreach (var (key, value) in items) target[key] = value;
    }

    /// <summary>Maps with items in the context, as an application does that passes them. A missing one is added and the map tried again.</summary>
    public static object MapWithItems(object source, Type from, Type to)
    {
        var method = Methods(_mapperFace, "Map").First(m => !m.IsGenericMethod && m.GetParameters() is { Length: 4 } p && p[1].ParameterType == typeof(Type) && p[2].ParameterType == typeof(Type));
        var items = new Dictionary<string, object>();
        var options = Delegate.CreateDelegate(method.GetParameters()[3].ParameterType, items, typeof(Library).GetMethod(nameof(AddItems), BindingFlags.Static | BindingFlags.NonPublic));
        while (true)
        {
            try { return Call(_mapper, method, source, from, to, options); }
            catch (Exception error) when (items.Count < 10 && MissingItem(error) is { } key && items.TryAdd(key, "item " + key)) { }
        }
    }

    static string MissingItem(Exception error)
    {
        for (; error != null; error = error.InnerException)
        {
            if (error is KeyNotFoundException && error.Message.Split('\'') is { Length: 3 } parts) return parts[1];
        }
        return null;
    }

    public static IEnumerable Project(Array source, Type from, Type to)
    {
        var query = typeof(Queryable).GetMethods().Single(m => m.Name == "AsQueryable" && m.IsGenericMethod).MakeGenericMethod(from).Invoke(null, new object[] { source });
        var project = _projections.GetMethods().Single(m => m.Name == "ProjectTo" && m.IsGenericMethod && m.GetParameters() is { Length: 3 } p
            && p[1].ParameterType == _configurationFace && p[2].ParameterType.IsArray).MakeGenericMethod(to);
        return (IEnumerable)Call(null, project, query, _configuration, Array.CreateInstance(project.GetParameters()[2].ParameterType.GetElementType(), 0));
    }

    /// <summary>Source, destination and profile of every map in the configuration, in an order that does not depend on the library.</summary>
    public static List<(Type From, Type To, string Profile)> Maps()
    {
        var all = (IEnumerable)Call(_configuration, _configuration.GetType().GetInterfaces().SelectMany(f => f.GetMethods()).First(m => m.Name == "GetAllTypeMaps" && m.GetParameters().Length == 0));
        return all.Cast<object>().Select(map => ((Type)Value(map, "SourceType"), (Type)Value(map, "DestinationType"), (string)Value(Value(map, "Profile"), "Name")))
            .OrderBy(m => Names.Write(m.Item1), StringComparer.Ordinal).ThenBy(m => Names.Write(m.Item2), StringComparer.Ordinal).ToList();
    }

    /// <summary>Maps between open generic types, which no version lists. Found by looking for them in the profiles.</summary>
    public static List<(Type From, Type To, string Profile)> OpenMaps()
    {
        var found = new List<(Type, Type, string)>();
        var profiles = _configuration.GetType().GetFields(Anything).Select(f => f.GetValue(_configuration)).OfType<IEnumerable>()
            .FirstOrDefault(many => many.GetType().GetElementType()?.Name == "ProfileMap" || many.GetType().GetGenericArguments().Any(a => a.Name == "ProfileMap"));
        foreach (var profile in profiles?.Cast<object>() ?? Enumerable.Empty<object>())
        {
            var type = profile.GetType();
            var member = type.GetFields(Anything).Where(f => f.Name.Contains("openTypeMap", StringComparison.OrdinalIgnoreCase)).Select(f => f.GetValue(profile)).OfType<IEnumerable>().FirstOrDefault();
            foreach (var entry in member?.Cast<object>() ?? Enumerable.Empty<object>())
            {
                // Some versions keep them in a list and some in a dictionary.
                var map = entry.GetType().Name.StartsWith("KeyValuePair", StringComparison.Ordinal) ? Value(entry, "Value") : entry;
                found.Add(((Type)Value(map, "SourceType"), (Type)Value(map, "DestinationType"), (string)Value(profile, "Name")));
            }
        }
        return found.Distinct().OrderBy(m => Names.Write(m.Item1), StringComparer.Ordinal).ThenBy(m => Names.Write(m.Item2), StringComparer.Ordinal).ToList();
    }

    static object Value(object target, string name)
    {
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetProperty(name, Anything | BindingFlags.DeclaredOnly) is { } property) return property.GetValue(target);
            if (type.GetField(name, Anything | BindingFlags.DeclaredOnly) is { } field) return field.GetValue(target);
        }
        if (name is "SourceType" or "DestinationType" && target.GetType().GetProperty("Types", Anything) is { } types) return Value(types.GetValue(target), name);
        foreach (var face in target.GetType().GetInterfaces())
        {
            if (face.GetProperty(name) is { } property) return property.GetValue(target);
        }
        throw new MissingMemberException(target.GetType().FullName, name);
    }

    /// <summary>What a container would hand to a resolver or converter that asks for its dependencies.</summary>
    public static object Service(Type type)
    {
        if (type == _mapperFace) return _mapper;
        if (type == _configurationFace) return _configuration;
        if (type == typeof(IServiceProvider)) return new Services();
        return new Filler("service " + type.FullName, Variant.Plain).Construct(type, 0);
    }

    public sealed class Services : IServiceProvider
    {
        public object GetService(Type type) => Service(type);
    }
}
