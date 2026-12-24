using AutoMapper.QueryableExtensions;

namespace AutoMapper;

/// <summary>What a <see cref="ResolutionContext"/> needs from the mapper it belongs to.</summary>
internal interface IInternalRuntimeMapper : IRuntimeMapper
{
    TDestination Map<TSource, TDestination>(TSource source, TDestination destination, ResolutionContext context,
        Type sourceType = null, Type destinationType = null, MemberMap memberMap = null);

    ResolutionContext DefaultContext { get; }
    Func<Type, object> ServiceCtor { get; }
    IConfigurationProvider ConfigurationProvider { get; }
}

/// <summary>Maps objects using a <see cref="MapperConfiguration"/>. Safe to share between threads.</summary>
public sealed class Mapper : IMapper, IInternalRuntimeMapper
{
    private readonly MapperConfiguration _configuration;
    private readonly ResolutionContext _defaultContext;

    public Mapper(IConfigurationProvider configuration) : this(configuration, configuration.Internal().ServiceCtor) { }

    public Mapper(IConfigurationProvider configuration, Func<Type, object> serviceCtor)
    {
        _configuration = (MapperConfiguration)(configuration ?? throw new ArgumentNullException(nameof(configuration)));
        ServiceCtor = serviceCtor ?? throw new ArgumentNullException(nameof(serviceCtor));
        _defaultContext = new(this);
    }

    public IConfigurationProvider ConfigurationProvider => _configuration;

    /// <summary>Creates resolvers, converters and mapping actions.</summary>
    public Func<Type, object> ServiceCtor { get; }

    ResolutionContext IInternalRuntimeMapper.DefaultContext => _defaultContext;

    public TDestination Map<TDestination>(object source) => MapCore(source, default(TDestination), _defaultContext);
    public TDestination Map<TSource, TDestination>(TSource source) => MapCore(source, default(TDestination), _defaultContext);
    public TDestination Map<TSource, TDestination>(TSource source, TDestination destination) => MapCore(source, destination, _defaultContext);
    public object Map(object source, Type sourceType, Type destinationType) => MapCore(source, (object)null, _defaultContext, sourceType, destinationType);
    public object Map(object source, object destination, Type sourceType, Type destinationType) => MapCore(source, destination, _defaultContext, sourceType, destinationType);

    public TDestination Map<TDestination>(object source, Action<IMappingOperationOptions<object, TDestination>> opts) => MapWithOptions(source, default, opts);
    public TDestination Map<TSource, TDestination>(TSource source, Action<IMappingOperationOptions<TSource, TDestination>> opts) => MapWithOptions(source, default, opts);
    public TDestination Map<TSource, TDestination>(TSource source, TDestination destination, Action<IMappingOperationOptions<TSource, TDestination>> opts) =>
        MapWithOptions(source, destination, opts);
    public object Map(object source, Type sourceType, Type destinationType, Action<IMappingOperationOptions<object, object>> opts) =>
        MapWithOptions(source, null, opts, sourceType, destinationType);
    public object Map(object source, object destination, Type sourceType, Type destinationType, Action<IMappingOperationOptions<object, object>> opts) =>
        MapWithOptions(source, destination, opts, sourceType, destinationType);

    public IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, object parameters = null, params Expression<Func<TDestination, object>>[] membersToExpand) =>
        source.ProjectTo(_configuration, parameters, membersToExpand);
    public IQueryable<TDestination> ProjectTo<TDestination>(IQueryable source, IDictionary<string, object> parameters, params string[] membersToExpand) =>
        source.ProjectTo<TDestination>(_configuration, parameters, membersToExpand);
    public IQueryable ProjectTo(IQueryable source, Type destinationType, IDictionary<string, object> parameters = null, params string[] membersToExpand) =>
        source.ProjectTo(destinationType, _configuration, parameters, membersToExpand);

    TDestination IInternalRuntimeMapper.Map<TSource, TDestination>(TSource source, TDestination destination, ResolutionContext context,
        Type sourceType, Type destinationType, MemberMap memberMap) => MapCore(source, destination, context, sourceType, destinationType, memberMap);

    private TDestination MapWithOptions<TSource, TDestination>(TSource source, TDestination destination, Action<IMappingOperationOptions<TSource, TDestination>> configure,
        Type sourceType = null, Type destinationType = null)
    {
        var options = new MappingOperationOptions<TSource, TDestination>(ServiceCtor);
        configure(options);
        options.BeforeMapAction?.Invoke(source, destination);
        destination = MapCore(source, destination, new(this, options), sourceType, destinationType);
        options.AfterMapAction?.Invoke(source, destination);
        return destination;
    }

    private TDestination MapCore<TSource, TDestination>(TSource source, TDestination destination, ResolutionContext context,
        Type sourceType = null, Type destinationType = null, MemberMap memberMap = null)
    {
        var plan = PlanFor(source, destination, sourceType, destinationType, memberMap);
        if (StackRoom.EnterLevel()) destination = MapStretch(plan, source, destination, context);
        else destination = ((Func<TSource, TDestination, ResolutionContext, TDestination>)plan)(source, destination, context);
        StackRoom.LeaveLevel();
        return destination;
    }

    /// <summary>
    /// Every map that can recurse without a limit comes through here once per level, which is why
    /// this is where the stack is checked.
    /// </summary>
    private Delegate PlanFor<TSource, TDestination>(TSource source, TDestination destination, Type sourceType, Type destinationType, MemberMap memberMap)
    {
        var requested = new TypePair(typeof(TSource), typeof(TDestination));
        var runtime = new TypePair(source?.GetType() ?? sourceType ?? typeof(TSource), destination?.GetType() ?? destinationType ?? typeof(TDestination));
        StackRoom.Ensure(runtime.SourceType, runtime.DestinationType);
        return _configuration.GetExecutionPlan(new(requested, runtime, memberMap));
    }

    /// <summary>One level that throws a too deep error afresh. See <see cref="StackRoom.EnterLevel"/>.</summary>
    /// <remarks>
    /// Thrown after the catch and not in it, where the stack below is given back. Any other error
    /// goes past untouched, with its whole stack trace.
    /// </remarks>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static TDestination MapStretch<TSource, TDestination>(Delegate plan, TSource source, TDestination destination, ResolutionContext context)
    {
        Exception stopped;
        try
        {
            return ((Func<TSource, TDestination, ResolutionContext, TDestination>)plan)(source, destination, context);
        }
        catch (Exception error) when (MappingFailures.IsTooDeep(error))
        {
            stopped = error;
        }
        throw stopped;
    }
}
