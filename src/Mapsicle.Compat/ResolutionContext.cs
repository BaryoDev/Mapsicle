using System.Runtime.CompilerServices;

namespace AutoMapper;

/// <summary>What is known about the current call to Map, handed to resolvers, converters and actions.</summary>
public sealed class ResolutionContext : IInternalRuntimeMapper
{
    private const string NoOptions = "Context.Items are only available when using a Map overload that takes Action<IMappingOperationOptions>! Consider using Context.TryGetItems instead.";

    private readonly IInternalRuntimeMapper _mapper;
    private readonly IMappingOperationOptions _options;
    private Dictionary<ContextCacheKey, object> _instanceCache;
    private Dictionary<TypePair, int> _typeDepth;

    internal ResolutionContext(IInternalRuntimeMapper mapper, IMappingOperationOptions options = null) => (_mapper, _options) = (mapper, options);

    /// <summary>The object set in the options of this call, or null.</summary>
    public object State => _options?.State;

    /// <summary>The items set in the options of this call. Throws when the call had no options.</summary>
    public Dictionary<string, object> Items => (_options ?? throw new InvalidOperationException(NoOptions)).Items;

    /// <summary>The options of this call. When the call had none, only ServiceCtor can be used.</summary>
    public IMappingOperationOptions Options => _options ?? new NoCallOptions(_mapper.ServiceCtor);

    public IConfigurationProvider ConfigurationProvider => _mapper.ConfigurationProvider;

    /// <summary>The items set in the options of this call, or false when the call had no options.</summary>
    public bool TryGetItems(out Dictionary<string, object> items) => (items = _options?.Items) != null;

    /// <summary>Maps further objects as part of this call.</summary>
    public IRuntimeMapper Mapper => this;

    /// <summary>Destinations already created in this call, for maps that preserve references.</summary>
    public Dictionary<ContextCacheKey, object> InstanceCache
    {
        get
        {
            CheckNotShared();
            return _instanceCache ??= [];
        }
    }

    // One context without options serves every call, on any thread, that has nothing to remember.
    internal bool IsDefault => this == _mapper.DefaultContext;

    ResolutionContext IInternalRuntimeMapper.DefaultContext => _mapper.DefaultContext;
    Func<Type, object> IInternalRuntimeMapper.ServiceCtor => _options?.ServiceCtor ?? _mapper.ServiceCtor;

    TDestination IMapperBase.Map<TDestination>(object source) => _mapper.Map(source, default(TDestination), this);
    TDestination IMapperBase.Map<TSource, TDestination>(TSource source) => _mapper.Map(source, default(TDestination), this);
    TDestination IMapperBase.Map<TSource, TDestination>(TSource source, TDestination destination) => _mapper.Map(source, destination, this);
    object IMapperBase.Map(object source, Type sourceType, Type destinationType) => _mapper.Map(source, (object)null, this, sourceType, destinationType);
    object IMapperBase.Map(object source, object destination, Type sourceType, Type destinationType) => _mapper.Map(source, destination, this, sourceType, destinationType);
    TDestination IInternalRuntimeMapper.Map<TSource, TDestination>(TSource source, TDestination destination, ResolutionContext context,
        Type sourceType, Type destinationType, MemberMap memberMap) => _mapper.Map(source, destination, context, sourceType, destinationType, memberMap);

    internal TDestination MapInternal<TSource, TDestination>(TSource source, TDestination destination, MemberMap memberMap) =>
        _mapper.Map(source, destination, this, memberMap: memberMap);

    internal object MapUntyped(object source, object destination, Type sourceType, Type destinationType, MemberMap memberMap = null) =>
        _mapper.Map(source, destination, this, sourceType, destinationType, memberMap);

    internal object CreateInstance(Type type) => ((IInternalRuntimeMapper)this).ServiceCtor(type)
        ?? throw new AutoMapperMappingException("Cannot create an instance of type " + type);

    internal object GetDestination(object source, Type destinationType) => InstanceCache.Find(new(source, destinationType));
    internal void CacheDestination(object source, Type destinationType, object destination) => InstanceCache[new(source, destinationType)] = destination;

    internal void IncrementTypeDepth(TypeMap typeMap) => TypeDepth[typeMap.Types]++;
    internal void DecrementTypeDepth(TypeMap typeMap) => TypeDepth[typeMap.Types]--;

    internal bool OverTypeDepth(TypeMap typeMap)
    {
        if (!TypeDepth.TryGetValue(typeMap.Types, out var depth))
        {
            TypeDepth[typeMap.Types] = depth = 1;
        }
        return depth > typeMap.MaxDepth;
    }

    /// <summary>Gives the call a context of its own when it is about to remember something.</summary>
    internal static void CheckContext(ref ResolutionContext resolutionContext)
    {
        if (resolutionContext.IsDefault)
        {
            resolutionContext = new(resolutionContext._mapper);
        }
    }

    private Dictionary<TypePair, int> TypeDepth
    {
        get
        {
            CheckNotShared();
            return _typeDepth ??= [];
        }
    }

    private void CheckNotShared()
    {
        if (IsDefault)
        {
            throw new InvalidOperationException(NoOptions);
        }
    }

    /// <summary>What a call without options has: services, and nowhere to keep anything.</summary>
    private sealed class NoCallOptions(Func<Type, object> serviceCtor) : IMappingOperationOptions
    {
        public Func<Type, object> ServiceCtor { get; } = serviceCtor;
        public Dictionary<string, object> Items => throw new InvalidOperationException(NoOptions);

        public object State
        {
            get => null;
            set => throw new InvalidOperationException(NoOptions);
        }

        public void ConstructServicesUsing(Func<Type, object> constructor) => throw new InvalidOperationException(NoOptions);
        public void BeforeMap(Action<object, object> beforeFunction) => throw new InvalidOperationException(NoOptions);
        public void AfterMap(Action<object, object> afterFunction) => throw new InvalidOperationException(NoOptions);
    }
}

/// <summary>A source object, by identity, and the type it was mapped to.</summary>
public readonly record struct ContextCacheKey(object Source, Type DestinationType)
{
    public bool Equals(ContextCacheKey other) => DestinationType == other.DestinationType && ReferenceEquals(Source, other.Source);
    public override int GetHashCode() => Compatibility.Combine(DestinationType.GetHashCode(), RuntimeHelpers.GetHashCode(Source));
}
