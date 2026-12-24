namespace AutoMapper;

/// <summary>The mapping calls available both from outside and from inside a resolver.</summary>
public interface IMapperBase
{
    /// <summary>Maps to a new <typeparamref name="TDestination"/>, using the runtime type of the source.</summary>
    TDestination Map<TDestination>(object source);

    /// <summary>Maps to a new <typeparamref name="TDestination"/>.</summary>
    TDestination Map<TSource, TDestination>(TSource source);

    /// <summary>Maps onto an existing object and returns it.</summary>
    TDestination Map<TSource, TDestination>(TSource source, TDestination destination);

    /// <summary>Maps to a new object when the types are only known at run time.</summary>
    object Map(object source, Type sourceType, Type destinationType);

    /// <summary>Maps onto an existing object when the types are only known at run time.</summary>
    object Map(object source, object destination, Type sourceType, Type destinationType);
}

/// <summary>Maps objects using a <see cref="MapperConfiguration"/>. Safe to share between threads.</summary>
public interface IMapper : IMapperBase
{
    /// <summary>Maps to a new object, with options for this call.</summary>
    TDestination Map<TDestination>(object source, Action<IMappingOperationOptions<object, TDestination>> opts);

    /// <summary>Maps to a new object, with options for this call.</summary>
    TDestination Map<TSource, TDestination>(TSource source, Action<IMappingOperationOptions<TSource, TDestination>> opts);

    /// <summary>Maps onto an existing object, with options for this call.</summary>
    TDestination Map<TSource, TDestination>(TSource source, TDestination destination, Action<IMappingOperationOptions<TSource, TDestination>> opts);

    /// <summary>Maps to a new object of a type known at run time, with options for this call.</summary>
    object Map(object source, Type sourceType, Type destinationType, Action<IMappingOperationOptions<object, object>> opts);

    /// <summary>Maps onto an existing object of a type known at run time, with options for this call.</summary>
    object Map(object source, object destination, Type sourceType, Type destinationType, Action<IMappingOperationOptions<object, object>> opts);

    /// <summary>The configuration this mapper was created from.</summary>
    IConfigurationProvider ConfigurationProvider { get; }

#if NET
    /// <summary>Creates resolvers, converters and mapping actions.</summary>
    Func<Type, object> ServiceCtor => ConfigurationProvider.Internal().ServiceCtor;
#endif

    /// <summary>Projects a query, so only the members the destination needs are read.</summary>
    /// <param name="source">The query.</param>
    /// <param name="parameters">An object whose properties replace captured variables of the same name in the configuration.</param>
    /// <param name="membersToExpand">Members configured with ExplicitExpansion to include.</param>
    IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, object parameters = null, params Expression<Func<TDestination, object>>[] membersToExpand);

    /// <summary>Projects a query, with parameters by name and members to expand by path.</summary>
    IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, IDictionary<string, object> parameters, params string[] membersToExpand);

    /// <summary>Projects a query to a type known at run time.</summary>
    IQueryable ProjectTo(IQueryable source, Type destinationType, IDictionary<string, object> parameters = null, params string[] membersToExpand);
}

/// <summary>The mapper a resolver or converter receives, which carries on the call it is part of.</summary>
public interface IRuntimeMapper : IMapperBase
{
}

/// <summary>Options for a single call to Map.</summary>
public interface IMappingOperationOptions
{
    /// <summary>Creates resolvers, converters and mapping actions.</summary>
    Func<Type, object> ServiceCtor { get; }

    /// <summary>Creates services with this function, falling back to the current one when it returns null.</summary>
    void ConstructServicesUsing(Func<Type, object> constructor);

    /// <summary>An object of your choice, available from <see cref="ResolutionContext.State"/>. Shares storage with <see cref="Items"/>.</summary>
    object State { get; set; }

    /// <summary>Named values, available from <see cref="ResolutionContext.Items"/>.</summary>
    Dictionary<string, object> Items { get; }

    /// <summary>Runs before the outermost map.</summary>
    void BeforeMap(Action<object, object> beforeFunction);

    /// <summary>Runs after the outermost map.</summary>
    void AfterMap(Action<object, object> afterFunction);
}

/// <summary>Options for a single call to Map, with typed actions.</summary>
public interface IMappingOperationOptions<TSource, TDestination> : IMappingOperationOptions
{
    /// <summary>Runs before the outermost map.</summary>
    void BeforeMap(Action<TSource, TDestination> beforeFunction);

    /// <summary>Runs after the outermost map.</summary>
    void AfterMap(Action<TSource, TDestination> afterFunction);
}

public sealed class MappingOperationOptions<TSource, TDestination>(Func<Type, object> serviceCtor) : IMappingOperationOptions<TSource, TDestination>
{
    public Func<Type, object> ServiceCtor { get; private set; } = serviceCtor;
    public object State { get; set; }
    public Dictionary<string, object> Items => (Dictionary<string, object>)(State ??= new Dictionary<string, object>());
    public Action<TSource, TDestination> BeforeMapAction { get; private set; }
    public Action<TSource, TDestination> AfterMapAction { get; private set; }

    public void BeforeMap(Action<TSource, TDestination> beforeFunction) => BeforeMapAction = beforeFunction;
    public void AfterMap(Action<TSource, TDestination> afterFunction) => AfterMapAction = afterFunction;

    public void ConstructServicesUsing(Func<Type, object> constructor)
    {
        var previous = ServiceCtor;
        ServiceCtor = type => constructor(type) ?? previous(type);
    }

    void IMappingOperationOptions.BeforeMap(Action<object, object> beforeFunction) => BeforeMapAction = (source, destination) => beforeFunction(source, destination);
    void IMappingOperationOptions.AfterMap(Action<object, object> afterFunction) => AfterMapAction = (source, destination) => afterFunction(source, destination);
}
