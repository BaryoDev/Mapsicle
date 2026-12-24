using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace Mapsicle.Fluent
{
    #region Configuration

    /// <summary>
    /// Fluent configuration for Mapsicle mappings.
    /// </summary>
    public class MapperConfiguration
    {
        private readonly List<ITypeMapConfiguration> _typeMaps = new();
        private readonly Dictionary<(Type, Type), ITypeMapConfiguration> _typeMapLookup = new();
        private readonly Dictionary<(Type, Type), Func<object, object>> _typeConverters = new();
        private bool _isSealed;
        private int _version;

        /// <summary>
        /// Bumped whenever anything a mapping plan is derived from changes.
        /// </summary>
        /// <remarks>
        /// <c>CreateMap</c> returns a live expression, so a member can be ignored, resolved or
        /// conditioned after a map has already run, and the next map has to honour it. That is why
        /// the override pass originally rebuilt its answer on every call. Caching the answer is
        /// only safe if every one of those mutators is visible here, so each of them touches this.
        /// </remarks>
        internal int Version => System.Threading.Volatile.Read(ref _version);

        internal void Touch() => System.Threading.Interlocked.Increment(ref _version);

        /// <summary>Builds a configuration from a callback.</summary>
        /// <param name="configure">Receives the configuration expression.</param>
        public MapperConfiguration(Action<IMapperConfigurationExpression> configure)
        {
            var expression = new MapperConfigurationExpression(this);
            configure(expression);
            Seal();
        }

        internal void AddTypeMap(ITypeMapConfiguration typeMap)
        {
            if (_isSealed) throw new InvalidOperationException("Configuration is sealed.");
            _typeMaps.Add(typeMap);
            _typeMapLookup[(typeMap.SourceType, typeMap.DestinationType)] = typeMap;
            Touch();
        }

        internal void AddTypeConverter(Type sourceType, Type destType, Func<object, object> converter)
        {
            if (_isSealed) throw new InvalidOperationException("Configuration is sealed.");
            _typeConverters[(sourceType, destType)] = converter;
            Touch();
        }

        internal void AddReverseMap(ITypeMapConfiguration reverseTypeMap)
        {
            if (_isSealed) throw new InvalidOperationException("Configuration is sealed.");
            // Add reverse mapping - this is called before Seal()
            _typeMaps.Add(reverseTypeMap);
            _typeMapLookup[(reverseTypeMap.SourceType, reverseTypeMap.DestinationType)] = reverseTypeMap;
            Touch();
        }

        private void Seal() => _isSealed = true;

        /// <summary>
        /// Validates that all destination members are mapped.
        /// Throws if any required members are unmapped.
        /// </summary>
        public void AssertConfigurationIsValid()
        {
            var errors = new List<string>();

            foreach (var typeMap in _typeMaps)
            {
                // A member counted as mapped when any source property was a prefix of its name, so
                // IdentityNumber passed next to an int Id and stayed empty, and a long into an int
                // passed on its name and was dropped. The engine's own binding decides now.
                var bound = Mapper.GetBoundMembers(typeMap.SourceType, typeMap.DestinationType);
                var sourceProps = Mapper.GetCachedReadableProperties(typeMap.SourceType);

                foreach (var destProp in Mapper.GetCachedWritableProperties(typeMap.DestinationType))
                {
                    if (typeMap.IsIgnored(destProp.Name)) continue;
                    if (destProp.GetCustomAttribute<IgnoreMapAttribute>() != null) continue;
                    if (typeMap.HasCustomMapping(destProp.Name)) continue;
                    if (bound.ContainsKey(destProp.Name)) continue;
                    if (MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)
                        && sourceProp != null
                        && GetTypeConverter(sourceProp.PropertyType, destProp.PropertyType) != null) continue;

                    errors.Add($"Unmapped member '{destProp.Name}' on '{typeMap.DestinationType.Name}' from '{typeMap.SourceType.Name}'");
                }
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Mapper configuration is invalid:\n{string.Join("\n", errors)}");
            }
        }

        /// <summary>
        /// Creates an IMapper instance from this configuration.
        /// </summary>
        public IMapper CreateMapper() => new FluentMapper(this);

        /// <summary>
        /// Gets the type map for the specified source and destination types.
        /// Used internally by Mapsicle.EntityFramework for ProjectTo.
        /// </summary>
        public ITypeMapConfiguration? GetTypeMap(Type sourceType, Type destType)
        {
            _typeMapLookup.TryGetValue((sourceType, destType), out var map);
            return map;
        }

        internal bool HasTypeConverters => _typeConverters.Count > 0;

        internal bool HasTypeConverterTo(Type destType)
        {
            foreach (var pair in _typeConverters.Keys)
            {
                if (pair.Item2 == destType) return true;
            }

            return false;
        }

        internal Func<object, object>? GetTypeConverter(Type sourceType, Type destType)
        {
            _typeConverters.TryGetValue((sourceType, destType), out var converter);
            return converter;
        }

        /// <summary>
        /// Gets all registered type maps.
        /// </summary>
        public IReadOnlyList<ITypeMapConfiguration> GetAllTypeMaps() => _typeMaps.AsReadOnly();
    }

    #endregion

    #region Configuration Expression

    /// <summary>
    /// The configuration surface handed to the callback passed to <see cref="MapperConfiguration"/>.
    /// </summary>
    /// <remarks>
    /// Configuring a pair here is optional. An unconfigured pair still maps by convention, so this
    /// is for the members convention gets wrong rather than for registration.
    /// </remarks>
    public interface IMapperConfigurationExpression
    {
        /// <summary>Begins configuring the map from <typeparamref name="TSource"/> to <typeparamref name="TDest"/>.</summary>
        /// <typeparam name="TSource">The source type.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <returns>The expression used to configure individual members.</returns>
        ITypeMapExpression<TSource, TDest> CreateMap<TSource, TDest>();

        /// <summary>Configures the map from <typeparamref name="TSource"/> to <typeparamref name="TDest"/> inline.</summary>
        /// <typeparam name="TSource">The source type.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="configure">Receives the same expression the other overload returns.</param>
        void CreateMap<TSource, TDest>(Action<ITypeMapExpression<TSource, TDest>> configure);

        /// <summary>
        /// Creates a global type converter that applies to all mappings between the given types.
        /// </summary>
        void CreateConverter<TSource, TDest>(Func<TSource, TDest> converter);
    }

    internal class MapperConfigurationExpression : IMapperConfigurationExpression
    {
        private readonly MapperConfiguration _config;

        public MapperConfigurationExpression(MapperConfiguration config) => _config = config;

        public ITypeMapExpression<TSource, TDest> CreateMap<TSource, TDest>()
        {
            var typeMap = new TypeMapConfiguration<TSource, TDest>();
            typeMap.SetParentConfiguration(_config);
            _config.AddTypeMap(typeMap);
            return typeMap;
        }

        public void CreateMap<TSource, TDest>(Action<ITypeMapExpression<TSource, TDest>> configure)
        {
            var expr = CreateMap<TSource, TDest>();
            configure(expr);
        }

        public void CreateConverter<TSource, TDest>(Func<TSource, TDest> converter)
        {
            _config.AddTypeConverter(typeof(TSource), typeof(TDest), src => converter((TSource)src)!);
        }
    }

    /// <summary>
    /// The configuration for one type pair, read by the mapper when it compiles that pair.
    /// </summary>
    public interface ITypeMapConfiguration
    {
        /// <summary>The type being mapped from.</summary>
        Type SourceType { get; }

        /// <summary>The type being mapped to.</summary>
        Type DestinationType { get; }

        /// <summary>Whether the named destination member was configured to be skipped.</summary>
        /// <param name="memberName">The destination member name.</param>
        bool IsIgnored(string memberName);

        /// <summary>Whether the named destination member has a configured resolver.</summary>
        /// <param name="memberName">The destination member name.</param>
        bool HasCustomMapping(string memberName);

        /// <summary>The configured resolver for the named member, or null.</summary>
        /// <param name="memberName">The destination member name.</param>
        Func<object, object>? GetCustomMapping(string memberName);

        /// <summary>The predicate deciding whether the named member is mapped at all, or null.</summary>
        /// <param name="memberName">The destination member name.</param>
        Func<object, bool>? GetCondition(string memberName);

        /// <summary>The configured source expression for the named member, or null.</summary>
        /// <remarks>Kept as an expression rather than a delegate so it can be translated by a query provider.</remarks>
        /// <param name="memberName">The destination member name.</param>
        LambdaExpression? GetExpressionMapping(string memberName);

        /// <summary>The hook to run before the pair is mapped, or null.</summary>
        Action<object, object>? GetBeforeMap();

        /// <summary>The hook to run after the pair is mapped, or null.</summary>
        Action<object, object>? GetAfterMap();

        /// <summary>The factory that constructs the destination, or null to construct it normally.</summary>
        Func<object, object>? GetConstructorFactory();

        /// <summary>The derived pairs registered for polymorphic mapping.</summary>
        IReadOnlyList<(Type DerivedSource, Type DerivedDest)> GetDerivedMappings();
    }

    /// <summary>
    /// Configures how one type pair maps. Every method returns the expression, so calls chain.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDest">The destination type.</typeparam>
    public interface ITypeMapExpression<TSource, TDest>
    {
        /// <summary>Configures one destination member.</summary>
        /// <typeparam name="TMember">The destination member type.</typeparam>
        /// <param name="destinationMember">Selects the member, for example <c>d => d.FullName</c>.</param>
        /// <param name="memberOptions">Configures where that member's value comes from.</param>
        /// <returns>This expression, for chaining.</returns>
        ITypeMapExpression<TSource, TDest> ForMember<TMember>(
            Expression<Func<TDest, TMember>> destinationMember,
            Action<IMemberConfigurationExpression<TSource, TDest, TMember>> memberOptions);

        /// <summary>Applies the same configuration to every destination member.</summary>
        /// <param name="memberOptions">Configuration applied to each member in turn.</param>
        /// <returns>This expression, for chaining.</returns>
        ITypeMapExpression<TSource, TDest> ForAllMembers(Action<IMemberConfigurationExpression<TSource, TDest, object>> memberOptions);

        /// <summary>
        /// Executes before mapping occurs.
        /// </summary>
        ITypeMapExpression<TSource, TDest> BeforeMap(Action<TSource, TDest> action);

        /// <summary>
        /// Executes after mapping completes.
        /// </summary>
        ITypeMapExpression<TSource, TDest> AfterMap(Action<TSource, TDest> action);

        /// <summary>
        /// Includes a derived type mapping. For polymorphic scenarios.
        /// </summary>
        ITypeMapExpression<TSource, TDest> Include<TDerivedSource, TDerivedDest>()
            where TDerivedSource : TSource
            where TDerivedDest : TDest;

        /// <summary>
        /// Specifies a factory function to construct the destination object.
        /// </summary>
        ITypeMapExpression<TSource, TDest> ConstructUsing(Func<TSource, TDest> factory);

        /// <summary>Registers the inverse pair and returns its expression for configuring.</summary>
        /// <returns>The expression for the destination-to-source map.</returns>
        ITypeMapExpression<TDest, TSource> ReverseMap();
    }

    internal class TypeMapConfiguration<TSource, TDest> : ITypeMapConfiguration, ITypeMapExpression<TSource, TDest>
    {
        private readonly Dictionary<string, Func<object, object>> _customMappings = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Func<object, bool>> _conditions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LambdaExpression> _expressionMappings = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _ignoredMembers = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(Type DerivedSource, Type DerivedDest)> _derivedMappings = new();
        private Action<TSource, TDest>? _beforeMap;
        private Action<TSource, TDest>? _afterMap;
        private Func<object, object>? _constructorFactory;
        private MapperConfiguration? _parentConfig;

        public Type SourceType => typeof(TSource);
        public Type DestinationType => typeof(TDest);

        public bool IsIgnored(string memberName) => _ignoredMembers.Contains(memberName);
        public bool HasCustomMapping(string memberName) => _customMappings.ContainsKey(memberName);
        public Func<object, object>? GetCustomMapping(string memberName)
        {
            _customMappings.TryGetValue(memberName, out var mapping);
            return mapping;
        }
        public Func<object, bool>? GetCondition(string memberName)
        {
            _conditions.TryGetValue(memberName, out var condition);
            return condition;
        }
        public LambdaExpression? GetExpressionMapping(string memberName)
        {
            _expressionMappings.TryGetValue(memberName, out var expr);
            return expr;
        }
        public Action<object, object>? GetBeforeMap()
        {
            if (_beforeMap == null) return null;
            return (s, d) => _beforeMap((TSource)s, (TDest)d);
        }
        public Action<object, object>? GetAfterMap()
        {
            if (_afterMap == null) return null;
            return (s, d) => _afterMap((TSource)s, (TDest)d);
        }
        public Func<object, object>? GetConstructorFactory() => _constructorFactory;
        public IReadOnlyList<(Type DerivedSource, Type DerivedDest)> GetDerivedMappings() => _derivedMappings;

        public ITypeMapExpression<TSource, TDest> ForMember<TMember>(
            Expression<Func<TDest, TMember>> destinationMember,
            Action<IMemberConfigurationExpression<TSource, TDest, TMember>> memberOptions)
        {
            var memberName = GetMemberName(destinationMember);
            var memberConfig = new MemberConfigurationExpression<TSource, TDest, TMember>(this, memberName);
            memberOptions(memberConfig);
            return this;
        }

        public ITypeMapExpression<TSource, TDest> ForAllMembers(Action<IMemberConfigurationExpression<TSource, TDest, object>> memberOptions)
        {
            var destProps = typeof(TDest).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite);

            foreach (var prop in destProps)
            {
                var memberConfig = new MemberConfigurationExpression<TSource, TDest, object>(this, prop.Name);
                memberOptions(memberConfig);
            }
            return this;
        }

        public ITypeMapExpression<TSource, TDest> BeforeMap(Action<TSource, TDest> action)
        {
            _beforeMap = action;
            _parentConfig?.Touch();
            return this;
        }

        public ITypeMapExpression<TSource, TDest> AfterMap(Action<TSource, TDest> action)
        {
            _afterMap = action;
            _parentConfig?.Touch();
            return this;
        }

        public ITypeMapExpression<TSource, TDest> Include<TDerivedSource, TDerivedDest>()
            where TDerivedSource : TSource
            where TDerivedDest : TDest
        {
            _derivedMappings.Add((typeof(TDerivedSource), typeof(TDerivedDest)));
            _parentConfig?.Touch();
            return this;
        }

        public ITypeMapExpression<TSource, TDest> ConstructUsing(Func<TSource, TDest> factory)
        {
            _constructorFactory = src => factory((TSource)src)!;
            _parentConfig?.Touch();
            return this;
        }

        public ITypeMapExpression<TDest, TSource> ReverseMap()
        {
            // Create reverse mapping and register with parent configuration
            var reverseMap = new TypeMapConfiguration<TDest, TSource>();
            reverseMap.SetParentConfiguration(_parentConfig);

            // Register reverse map with parent config if available
            _parentConfig?.AddReverseMap(reverseMap);

            return reverseMap;
        }

        internal void SetParentConfiguration(MapperConfiguration? config)
        {
            _parentConfig = config;
        }

        internal void AddIgnore(string memberName)
        {
            _ignoredMembers.Add(memberName);
            _parentConfig?.Touch();
        }

        internal void AddCustomMapping(string memberName, Func<object, object> mapping)
        {
            _customMappings[memberName] = mapping;
            _parentConfig?.Touch();
        }

        internal void AddExpressionMapping(string memberName, LambdaExpression expression)
        {
            _expressionMappings[memberName] = expression;
            _parentConfig?.Touch();
        }

        // ResolveUsing replaces an earlier MapFrom, and the expression has to go with it. Kept,
        // ProjectTo took it for the active rule and selected the column the resolver masks.
        internal void RemoveExpressionMapping(string memberName) => _expressionMappings.Remove(memberName);

        internal void AddCondition(string memberName, Func<object, bool> condition)
        {
            _conditions[memberName] = condition;
            _parentConfig?.Touch();
        }

        private static string GetMemberName<TMember>(Expression<Func<TDest, TMember>> expression)
        {
            if (expression.Body is MemberExpression memberExpr)
                return memberExpr.Member.Name;
            throw new ArgumentException("Expression must be a member access expression");
        }
    }

    #endregion

    #region Member Configuration

    /// <summary>
    /// Configures where one destination member's value comes from.
    /// </summary>
    /// <typeparam name="TSource">The source type.</typeparam>
    /// <typeparam name="TDest">The destination type.</typeparam>
    /// <typeparam name="TMember">The destination member type.</typeparam>
    public interface IMemberConfigurationExpression<TSource, TDest, TMember>
    {
        /// <summary>Reads the member from a source expression rather than by name.</summary>
        /// <typeparam name="TSourceMember">The source member type.</typeparam>
        /// <param name="sourceMember">Selects the source value, for example <c>s => s.First + " " + s.Last</c>.</param>
        void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember);

        /// <summary>Computes the member with a delegate.</summary>
        /// <remarks>Unlike <see cref="MapFrom"/> this is opaque to a query provider, so it cannot be translated to SQL.</remarks>
        /// <typeparam name="TResult">The computed type.</typeparam>
        /// <param name="resolver">Produces the value from the source.</param>
        void ResolveUsing<TResult>(Func<TSource, TResult> resolver);

        /// <summary>Leaves this member at its destination default.</summary>
        void Ignore();

        /// <summary>Maps this member only when the predicate holds for the source.</summary>
        /// <param name="condition">Decides whether the member is mapped.</param>
        void Condition(Func<TSource, bool> condition);
    }

    internal class MemberConfigurationExpression<TSource, TDest, TMember>
        : IMemberConfigurationExpression<TSource, TDest, TMember>
    {
        private readonly TypeMapConfiguration<TSource, TDest> _typeMap;
        private readonly string _memberName;

        public MemberConfigurationExpression(TypeMapConfiguration<TSource, TDest> typeMap, string memberName)
        {
            _typeMap = typeMap;
            _memberName = memberName;
        }

        public void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember)
        {
            var compiled = sourceMember.Compile();
            _typeMap.AddCustomMapping(_memberName, src => compiled((TSource)src)!);
            // Also store expression for ProjectTo SQL translation
            _typeMap.AddExpressionMapping(_memberName, sourceMember);
        }

        public void ResolveUsing<TResult>(Func<TSource, TResult> resolver)
        {
            _typeMap.RemoveExpressionMapping(_memberName);
            _typeMap.AddCustomMapping(_memberName, src => resolver((TSource)src)!);
        }

        public void Ignore()
        {
            _typeMap.AddIgnore(_memberName);
        }

        public void Condition(Func<TSource, bool> condition)
        {
            _typeMap.AddCondition(_memberName, src => condition((TSource)src));
        }
    }

    #endregion

    #region IMapper

    /// <summary>
    /// Instance-based mapper created from MapperConfiguration.
    /// </summary>
    public interface IMapper
    {
        /// <summary>Maps a source of unknown static type into a new <typeparamref name="TDest"/>.</summary>
        /// <remarks>
        /// The pair that applies is the one registered for the type of the instance. With none,
        /// it is the nearest pair above it: a base class is as far as the steps up to it, and an
        /// interface is as far as the class that brought it in. The order the pairs were
        /// registered in is not looked at. A pair registered for a base class or an interface
        /// reads the members of that type only. With no pair at all the instance is mapped by
        /// convention.
        /// </remarks>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object, or null.</param>
        /// <returns>The mapped instance, or the destination default when source is null.</returns>
        /// <exception cref="InvalidOperationException">
        /// Two pairs fit the instance equally, such as one for a class and one for an interface
        /// that class implements. Thrown when the pair is first mapped.
        /// </exception>
        TDest? Map<TDest>(object? source);

        /// <summary>Maps a statically-typed source into a new <typeparamref name="TDest"/>.</summary>
        /// <remarks>
        /// The pair is chosen for the type of the instance, as with
        /// <see cref="Map{TDest}(object)"/>, so a source declared as a base class, an interface or
        /// <c>object</c> goes through the pair for what it holds. <typeparamref name="TSource"/>
        /// decides only between pairs that fit the instance equally.
        /// </remarks>
        /// <typeparam name="TSource">The type the source is declared as.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object, or null.</param>
        /// <returns>The mapped instance, or the destination default when source is null.</returns>
        /// <exception cref="InvalidOperationException">
        /// Two pairs fit the instance equally and neither is registered for <typeparamref name="TSource"/>.
        /// </exception>
        TDest? Map<TSource, TDest>(TSource? source);

        /// <summary>Maps onto an existing destination instead of constructing one.</summary>
        /// <remarks>
        /// A directly-assignable reference-typed member is shared with the source rather than
        /// copied, so mutating the source afterwards reaches into the destination. A member whose
        /// pair has a map in the configuration is mapped through that map instead. The pair is
        /// chosen for the type of the source instance and the type of the destination handed in,
        /// as with <see cref="Map{TSource, TDest}(TSource)"/>, not for
        /// <typeparamref name="TSource"/> and <typeparamref name="TDest"/>. The members written
        /// are those of <typeparamref name="TDest"/>, or of the pair's destination type when the
        /// pair is registered for a type below it.
        /// </remarks>
        /// <typeparam name="TSource">The type the source is declared as.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="destination">The instance to populate.</param>
        /// <returns>The same destination instance.</returns>
        /// <exception cref="InvalidOperationException">
        /// Two pairs fit the instance equally and neither is registered for <typeparamref name="TSource"/>.
        /// </exception>
        TDest Map<TSource, TDest>(TSource source, TDest destination);
    }

    /// <summary>A mapper that can say which configuration it maps by.</summary>
    /// <remarks>
    /// Audit and NamingConventions read the configuration to learn which members a pair ignores
    /// or resolves. They used to ask whether the mapper was a <c>FluentMapper</c>, so a mapper
    /// wrapped in <c>CachedMapper</c> looked like one with no configuration: the audit reported
    /// an ignored member as mapped and carried its source value, and the convention pass filled
    /// it. A wrapper passes the question on to the mapper it wraps.
    /// </remarks>
    internal interface IConfiguredMapper
    {
        /// <summary>The configuration, or null when the mapper cannot tell.</summary>
        MapperConfiguration? Configuration { get; }
    }

    internal class FluentMapper : IMapper, IConfiguredMapper
    {
        private readonly MapperConfiguration _config;
        private readonly ConcurrentDictionary<(Type, Type), Delegate> _compiledMappers = new();

        // Whether any pair maps a type onto itself or onto something it derives from. Only such a
        // pair copies an instance the convention pass would have handed over by reference, so
        // only then can one call come to the same instance twice. See CopyScope.
        private readonly bool _copiesOnce;

        public FluentMapper(MapperConfiguration config)
        {
            _config = config;
            _copiesOnce = HasPairOntoItsOwnKind(config);
        }

        internal MapperConfiguration Configuration => _config;

        MapperConfiguration? IConfiguredMapper.Configuration => _config;

        // Each public door holds one object count for the call, so a root collection's items, or
        // an existing destination's members, share one MaxObjectsPerCall instead of one each. The
        // fluent mapper does not read Mapper.PreserveReferences: the setting is off for as long as
        // a fluent door runs, even inside a core call that has it on.
        public TDest? Map<TDest>(object? source)
        {
            var held = Mapper.HoldFluentCall(out var preserving);
            try
            {
                Mapper.HandedIn(held, source);
                return MapObject<TDest>(source);
            }
            finally
            {
                Mapper.ReleaseFluentCall(held, preserving);
            }
        }

        public TDest? Map<TSource, TDest>(TSource? source)
        {
            var held = Mapper.HoldFluentCall(out var preserving);
            try
            {
                Mapper.HandedIn(held, source);
                return MapDeclared<TSource, TDest>(source);
            }
            finally
            {
                Mapper.ReleaseFluentCall(held, preserving);
            }
        }

        public TDest Map<TSource, TDest>(TSource source, TDest destination)
        {
            var held = Mapper.HoldFluentCall(out var preserving);
            try
            {
                return MapOnto(source, destination);
            }
            finally
            {
                Mapper.ReleaseFluentCall(held, preserving);
            }
        }

        private TDest? MapObject<TDest>(object? source)
        {
            if (source is null) return default;

            var sourceType = source.GetType();
            return _copiesOnce
                ? MapInScope<TDest>(source, sourceType, null)
                : MapInternal<TDest>(source, sourceType);
        }

        private TDest? MapDeclared<TSource, TDest>(TSource? source)
        {
            if (source is null) return default;

            // TSource is what the caller's variable is declared as, which can sit above what it
            // holds. Planning for the declared type found no pair for a User passed as an IUser or
            // as object, so the call fell through to the core mapper and the pair's Ignore was
            // skipped, while Map<TDest>(object) on the same instance applied it.
            var sourceType = typeof(TSource);
            OverridePlan? plan = null;

            // True for a reference type and for Nullable<T>, which holds a T: testing for a value
            // type here sent Map<UserS?, View>(s) to the core mapper past the pair for UserS.
            if (default(TSource) is null)
            {
                var held = source.GetType();
                if (!ReferenceEquals(held, sourceType))
                {
                    plan = PlanForInstance<TDest>(held, ref sourceType);

                    if (CollectionShapeFor<TDest>.Shape != null)
                    {
                        return MapCollectionDeclaredAs<TDest>(source, sourceType, plan, typeof(TSource));
                    }
                }
            }

            return _copiesOnce
                ? MapInScope<TDest>(source, sourceType, plan)
                : MapInternal<TDest>(source, sourceType, plan);
        }

        /// <summary>
        /// The plan for an instance whose type is not the one the caller named.
        /// </summary>
        private OverridePlan PlanForInstance<TDest>(Type held, ref Type sourceType)
        {
            var plan = GetPlan<TDest>(held, sourceType);

            // A converter is found by its exact pair, so one registered for the declared type is
            // still the one to use when nothing is configured for the instance's own type.
            if (plan.Converter is null && plan.TypeMap is null
                && _config.GetTypeConverter(sourceType, typeof(TDest)) != null)
            {
                return GetPlan<TDest>(sourceType);
            }

            sourceType = held;
            return plan;
        }

        /// <summary>
        /// Maps a collection held as another type than its own: an <c>Owner[]</c> passed as a
        /// <c>Member[]</c>, or a <c>List&lt;Owner&gt;</c> as an <c>IEnumerable&lt;Member&gt;</c>.
        /// </summary>
        /// <remarks>
        /// What the holder declares settles a tie between the pairs for an element when the
        /// collection's own element type names neither. Only the collection's own type was asked,
        /// so such a collection threw on a tie its declaration settles.
        /// </remarks>
        private TDest? MapCollectionDeclaredAs<TDest>(object source, Type sourceType, OverridePlan plan, Type declared)
        {
            if (plan.Converter is null && source is System.Collections.IEnumerable sequence && source is not string)
            {
                CopyScope? scope = null;
                if (_copiesOnce)
                {
                    scope = _copyScope ??= new CopyScope();
                    scope.Depth++;
                }

                try
                {
                    if (CollectionShapeFor<TDest>.Shape!.Map(this, sequence, declared) is { } filled) return (TDest)filled;
                }
                finally
                {
                    scope?.Leave();
                }
            }

            return _copiesOnce
                ? MapInScope<TDest>(source, sourceType, plan)
                : MapInternal<TDest>(source, sourceType, plan);
        }

        private TDest? MapInScope<TDest>(object source, Type sourceType, OverridePlan? plan)
        {
            var scope = _copyScope ??= new CopyScope();
            scope.Depth++;

            try
            {
                return MapInternal<TDest>(source, sourceType, plan);
            }
            finally
            {
                scope.Leave();
            }
        }

        private TDest MapOnto<TSource, TDest>(TSource source, TDest destination)
        {
            if (source is null || destination is null) return destination;

            // The instance decides which pair applies, as it does on the constructing doors, and
            // so does the destination handed in.
            var sourceType = default(TSource) is null ? source.GetType() : typeof(TSource);
            var destType = typeof(TDest).IsValueType ? typeof(TDest) : destination.GetType();
            var plan = ReferenceEquals(destType, typeof(TDest))
                ? GetInPlacePlan(sourceType, destType, typeof(TSource))
                : GetInPlacePlanOnto(sourceType, destType, typeof(TDest), typeof(TSource));
            var typeMap = plan.TypeMap;

            // A member that maps back through this mapper can lead to this source again, so the
            // level is counted the way the core counts its own. A plan with no such member cannot
            // recurse here and pays nothing.
            object? counted = plan.RoutesNested ? source : null;
            if (counted != null
                && !(plan.Step is null || plan.CopiesOnce ? Mapper.IncrementDepth(counted, plan) : Mapper.IncrementDepth(counted, plan.Step, true)))
            {
                return destination;
            }

            CopyScope? copies = null;
            if (_copiesOnce)
            {
                copies = _copyScope ??= new CopyScope();
                copies.Depth++;
            }

            object? replaced = null;
            var replacedOrder = 0;
            var recorded = false;
            var finished = false;

            try
            {
                // A member that points back at this source receives this destination. It asks by
                // the type it is declared as, which is TDest far more often than the type of the
                // object handed in, so that is what the destination is kept as.
                if (plan.CopiesOnce)
                {
                    copies!.TryGet(plan.CopiedFor, source, typeof(TDest), out replaced!, out replacedOrder);
                    copies.Add(plan.CopiedFor, source, typeof(TDest), destination);
                    recorded = true;
                }

                typeMap?.GetBeforeMap()?.Invoke(source, destination);

                if (typeof(TDest).IsValueType)
                {
                    object boxed = destination;
                    plan.Convention(source, boxed);
                    plan.Overrides?.Invoke(source, boxed);
                    destination = (TDest)boxed;
                }
                else
                {
                    plan.Convention(source, destination);
                    plan.Overrides?.Invoke(source, destination);
                }

                typeMap?.GetAfterMap()?.Invoke(source, destination);

                finished = true;
                return destination;
            }
            finally
            {
                // A destination this call did not finish filling is not handed to anyone who asks
                // for this source later in the same outer call.
                if (recorded && !finished) copies!.Undo(plan.CopiedFor, source, typeof(TDest), destination, replaced, replacedOrder);

                copies?.Leave();
                if (counted != null)
                {
                    if (plan.Step is null || plan.CopiesOnce) Mapper.DecrementDepth(counted, plan);
                    else Mapper.DecrementDepth(counted, plan.Step, true);
                }
            }
        }

        /// <summary>
        /// The in-place map for one pair: the core convention pass, then configuration.
        /// </summary>
        /// <remarks>
        /// This used to be its own plan that copied a member only when the two types matched
        /// exactly, so an int into a long and a nested object were both skipped here while the
        /// constructing path mapped them. The convention pass is now the core one, skipping every
        /// member configuration decides. In place, an ignored member and a failed condition leave
        /// the destination's value alone rather than writing the default.
        /// </remarks>
        private sealed class InPlacePlan
        {
            internal readonly int Version;
            internal readonly ITypeMapConfiguration? TypeMap;
            internal readonly Action<object, object> Convention;
            internal readonly Action<object, object>? Overrides;

            /// <summary>Some member of this pair maps back through this mapper.</summary>
            internal readonly bool RoutesNested;

            /// <summary>See <see cref="OverridePlan.Step"/>.</summary>
            internal object? Step;

            /// <summary>The pair maps an instance onto its own kind. See <see cref="CopyScope"/>.</summary>
            internal readonly bool CopiesOnce;

            /// <summary>The pairs that fit equally well, when the instance alone cannot pick one.</summary>
            internal readonly ITypeMapConfiguration[]? Tied;

            /// <summary>What the copies made through this plan are kept by. See <see cref="CopyScope"/>.</summary>
            internal readonly object CopiedFor;

            internal InPlacePlan(
                int version, ITypeMapConfiguration? typeMap, Action<object, object> convention, Action<object, object>? overrides,
                bool routesNested, bool copiesOnce, object copiedFor)
            {
                Version = version;
                TypeMap = typeMap;
                Convention = convention;
                Overrides = overrides;
                RoutesNested = routesNested;
                CopiesOnce = copiesOnce;
                CopiedFor = copiedFor;
            }

            internal InPlacePlan(int version, ITypeMapConfiguration[] tied)
            {
                Version = version;
                Tied = tied;
                Convention = static (_, _) => { };
                CopiedFor = tied;
            }
        }

        private readonly ConcurrentDictionary<(Type, Type), InPlacePlan> _inPlacePlans = new();

        // One object per destination type, for this mapper only. It is what an instance is on the
        // path for, so a constructing map and a map onto an existing destination see each other's
        // steps, and neither sees the step the core takes when it builds the same pair.
        private readonly ConcurrentDictionary<Type, object> _steps = new();

        /// <summary>The path key for a pair whose source can hold its own type again, or null.</summary>
        private object? StepFor(Type sourceType, Type destType) =>
            Mapper.CanReachItself(sourceType) ? _steps.GetOrAdd(destType, static _ => new object()) : null;
        private readonly ConcurrentDictionary<(Type, Type, ITypeMapConfiguration), InPlacePlan> _inPlacePlansByPair = new();
        private readonly ConcurrentDictionary<(Type, Type, ITypeMapConfiguration), InPlacePlan> _inPlacePlansByNamedPair = new();
        private readonly ConcurrentDictionary<(Type, Type), (int Version, PairChoice Choice)> _pairsOnto = new();

        /// <summary>
        /// The plan for filling an object whose type is not the one the caller named as TDest.
        /// </summary>
        /// <remarks>
        /// The object handed in decides which pair applies. Planning for TDest skipped the Ignore
        /// of a pair registered with Include when the object passed was the included destination
        /// type. It does not decide which members are written: those are the members of TDest,
        /// or of the pair's destination type when the pair is registered for a type below TDest.
        /// </remarks>
        /// <param name="sourceType">The type of the instance being mapped.</param>
        /// <param name="heldDest">The type of the destination object.</param>
        /// <param name="declaredDest">The type the caller named as the destination.</param>
        /// <param name="named">The type the caller named as the source, which settles a tie.</param>
        private InPlacePlan GetInPlacePlanOnto(Type sourceType, Type heldDest, Type declaredDest, Type? named)
        {
            var version = _config.Version;
            var key = (sourceType, heldDest);

            if (!_pairsOnto.TryGetValue(key, out var chosen) || chosen.Version != version)
            {
                chosen = (version, ChoosePair(sourceType, heldDest, ontoExisting: true));
                _pairsOnto[key] = chosen;
            }

            var pair = chosen.Choice.Tied != null
                ? PairNamed(chosen.Choice.Tied, named, sourceType, heldDest)
                : chosen.Choice.Pair;

            // A pair that fits TDest fits the object too, so none here means none there.
            if (pair is null) return GetInPlacePlan(sourceType, declaredDest, named);

            var written = pair.DestinationType.IsAssignableFrom(declaredDest) ? declaredDest : pair.DestinationType;
            var byPair = (sourceType, written, pair);

            // A pair the named type picked keeps its copies apart, so its plans are kept apart too.
            var picked = chosen.Choice.Tied != null;
            var plans = picked ? _inPlacePlansByNamedPair : _inPlacePlansByPair;

            if (!plans.TryGetValue(byPair, out var plan) || plan.Version != version)
            {
                plan = InPlacePlanFor(
                    version, sourceType, written, pair,
                    picked || (written == declaredDest && IsTiedWhenBuilt(sourceType, declaredDest)) ? CopiesOfNamedPair(pair) : this);
                plans[byPair] = plan;
            }

            return plan;
        }

        /// <param name="sourceType">The type of the instance being mapped.</param>
        /// <param name="destType">The type of the destination being filled.</param>
        /// <param name="named">The type the caller named as the source, which settles a tie.</param>
        private InPlacePlan GetInPlacePlan(Type sourceType, Type destType, Type? named)
        {
            var key = (sourceType, destType);
            var version = _config.Version;

            if (!_inPlacePlans.TryGetValue(key, out var plan) || plan.Version != version)
            {
                // The pair for a base type applies to a derived instance, as it does when
                // constructing. Only the exact pair was looked up here, so Map(admin, view) skipped
                // an Ignore that Map<UserView>(admin) applied.
                var choice = ChoosePair(sourceType, destType, ontoExisting: true);

                plan = choice.Tied != null
                    ? new InPlacePlan(version, choice.Tied)
                    : InPlacePlanFor(
                        version, sourceType, destType, choice.Pair,
                        choice.Pair != null && IsTiedWhenBuilt(sourceType, destType) ? CopiesOfNamedPair(choice.Pair) : this);
                _inPlacePlans[key] = plan;
            }

            if (plan.Tied is null) return plan;

            var pair = PairNamed(plan.Tied, named, sourceType, destType);
            var byPair = (sourceType, destType, pair);

            if (!_inPlacePlansByNamedPair.TryGetValue(byPair, out var chosen) || chosen.Version != version)
            {
                chosen = InPlacePlanFor(version, sourceType, destType, pair, CopiesOfNamedPair(pair));
                _inPlacePlansByNamedPair[byPair] = chosen;
            }

            return chosen;
        }

        /// <summary>
        /// Whether building a new destination for the pair of types has to ask the named type,
        /// where filling an existing one does not.
        /// </summary>
        /// <remarks>
        /// A pair reached through <c>Include</c> is a candidate only when the destination is
        /// built, so it can tie there with the pair that fills an existing destination alone.
        /// The destination handed in was then kept by the mapper and looked for by the pair, and
        /// a child that pointed back at the root got a second copy of it for its parent.
        /// </remarks>
        private bool IsTiedWhenBuilt(Type sourceType, Type destType) =>
            ChoosePair(sourceType, destType, ontoExisting: false).Tied != null;

        /// <param name="version">The configuration version the plan is built under.</param>
        /// <param name="sourceType">The type of the instance being mapped.</param>
        /// <param name="destType">The type whose members are written.</param>
        /// <param name="typeMap">The pair that applies, or null for none.</param>
        /// <param name="copiedFor">What the copies made through the plan are kept by.</param>
        private InPlacePlan InPlacePlanFor(
            int version, Type sourceType, Type destType, ITypeMapConfiguration? typeMap, object copiedFor)
        {
            // A pair registered for a base class or an interface of the instance speaks for the
            // members of that type, so the plan is the one for the pair's own source type.
            if (typeMap != null && typeMap.SourceType != sourceType)
            {
                var ownKey = (typeMap.SourceType, destType, typeMap);
                if (!_inPlacePlansByPair.TryGetValue(ownKey, out var own) || own.Version != version)
                {
                    own = InPlacePlanFor(version, typeMap.SourceType, destType, typeMap, this);
                    _inPlacePlansByPair[ownKey] = own;
                }

                return new InPlacePlan(
                    version, typeMap, own.Convention, own.Overrides, own.RoutesNested,
                    CopiesOnceFor(typeMap, sourceType, destType), copiedFor)
                {
                    Step = own.RoutesNested ? StepFor(sourceType, destType) : null,
                };
            }

            var memberConverters = MemberConverters(sourceType, destType);
            var routes = RoutesFor(sourceType, destType);

            List<string>? skip = null;
            var actions = new List<Action<object, object>>();

            foreach (var destProp in destType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!destProp.CanWrite) continue;
                var name = destProp.Name;

                if (typeMap?.IsIgnored(name) == true)
                {
                    (skip ??= new List<string>()).Add(name);
                    continue;
                }

                var condition = typeMap?.GetCondition(name);
                var resolve = ResolverFor(typeMap, memberConverters, name);
                if (condition is null && resolve is null) continue;

                (skip ??= new List<string>()).Add(name);

                if (resolve != null)
                {
                    var set = CompileSetter(destType, destProp);
                    actions.Add(condition is null
                        ? (s, d) => set(d, resolve(s))
                        : (s, d) => { if (condition(s)) set(d, resolve(s)); });
                }
                else
                {
                    var single = routes?.Members != null && routes.Members.TryGetValue(name, out var routed)
                        ? routed
                        : ConventionFor(sourceType, destType, EveryMemberBut(destType, name), routes);
                    actions.Add((s, d) => { if (condition!(s)) single(s, d); });
                }
            }

            if (routes?.Members != null)
            {
                foreach (var member in routes.Members)
                {
                    if (skip != null && skip.Contains(member.Key, StringComparer.OrdinalIgnoreCase)) continue;

                    (skip ??= new List<string>()).Add(member.Key);
                    actions.Add(member.Value);
                }
            }

            var plan = new InPlacePlan(
                version,
                typeMap,
                ConventionFor(sourceType, destType, skip, routes),
                Combine(actions),
                routes != null,
                CopiesOnceFor(typeMap, sourceType, destType),
                copiedFor)
            {
                Step = routes != null ? StepFor(sourceType, destType) : null,
            };

            return plan;
        }

        private static string[] EveryMemberBut(Type destType, string name) =>
            EveryMemberBut(destType, new[] { name });

        private static string[] EveryMemberBut(Type destType, IReadOnlyCollection<string> kept)
        {
            var names = new List<string>();
            foreach (var member in destType.GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                if (member is PropertyInfo or FieldInfo
                    && !kept.Contains(member.Name, StringComparer.OrdinalIgnoreCase))
                {
                    names.Add(member.Name);
                }
            }
            return names.ToArray();
        }

        private static Action<object, object>? Combine(List<Action<object, object>> actions)
        {
            if (actions.Count == 0) return null;
            if (actions.Count == 1) return actions[0];

            var steps = actions.ToArray();
            return (s, d) =>
            {
                for (var i = 0; i < steps.Length; i++) steps[i](s, d);
            };
        }

        /// <summary>
        /// A member's configured resolver, or the registered converter between its source and
        /// destination member types.
        /// </summary>
        private static Func<object, object?>? ResolverFor(
            ITypeMapConfiguration? typeMap, Dictionary<string, Func<object, object?>>? memberConverters, string name)
        {
            var custom = typeMap?.GetCustomMapping(name);
            if (custom != null) return custom;

            return memberConverters != null && memberConverters.TryGetValue(name, out var convert) ? convert : null;
        }

        /// <summary>
        /// The destination members whose source member has a registered converter, keyed by name.
        /// </summary>
        /// <remarks>
        /// <c>CreateConverter</c> was consulted only for the top-level pair. A <c>Money</c> member
        /// into a <c>decimal</c> stayed at its default, and into a <c>string</c> it got
        /// <c>Money.ToString()</c>, with the converter never called.
        /// </remarks>
        private Dictionary<string, Func<object, object?>>? MemberConverters(Type sourceType, Type destType)
        {
            if (!_config.HasTypeConverters) return null;

            Dictionary<string, Func<object, object?>>? result = null;
            var sourceProps = Mapper.GetCachedReadableProperties(sourceType);

            foreach (var destProp in destType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!destProp.CanWrite) continue;
                if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp) || sourceProp is null) continue;

                var converter = _config.GetTypeConverter(sourceProp.PropertyType, destProp.PropertyType);
                if (converter is null) continue;

                var read = CompileGetter(sourceType, sourceProp);
                result ??= new Dictionary<string, Func<object, object?>>(StringComparer.OrdinalIgnoreCase);

                var declared = sourceProp.PropertyType;
                if (declared.IsValueType || declared.IsSealed)
                {
                    result[destProp.Name] = s => read(s) is { } value ? converter(value) : null;
                    continue;
                }

                // The member can hold an instance of a type below the one it declares, and the
                // configuration can have a pair for that type. The converter for the declared
                // type was applied to whatever the member held, so a Derived in a member declared
                // Base skipped the Ignore of the pair for Derived, which Map<Base, View>(derived)
                // and a list of Base both apply.
                var holder = NewHolder(destProp.PropertyType, Unconfigured.ByConvention, declared);
                var held = (Func<object, Func<object, object>, object?>)Delegate.CreateDelegate(
                    typeof(Func<object, Func<object, object>, object?>),
                    holder,
                    holder.GetType().GetMethod(nameof(NestedMember<object>.MapOrConvert))!);

                result[destProp.Name] = s => read(s) is { } value
                    ? ReferenceEquals(value.GetType(), declared) ? converter(value) : held(value, converter)
                    : null;
            }

            return result;
        }

        private static Func<object, object?> CompileGetter(Type sourceType, PropertyInfo sourceProp)
        {
            var source = Expression.Parameter(typeof(object), "s");
            var body = Expression.Convert(Expression.Property(Expression.Convert(source, sourceType), sourceProp), typeof(object));
            return Expression.Lambda<Func<object, object?>>(body, source).Compile();
        }

        private TDest? MapInternal<TDest>(object source, Type sourceType, OverridePlan? resolved = null)
        {
            // One lookup, not four. This used to ask the configuration for a converter, then ask
            // whether the destination was a collection, then ask for a type map, then ask for the
            // override plan, on every map. All four answers depend only on the pair and the
            // configuration version, so they are settled together and kept together.
            var plan = resolved ?? GetPlan<TDest>(sourceType);

            if (plan.Converter != null)
            {
                return (TDest)plan.Converter(source);
            }

            // A collection destination maps element by element through the configured map. Without
            // this the whole call fell through to the core mapper, which knows nothing about this
            // configuration, so ForMember, Condition and Ignore were all skipped for collections
            // while working for a single object. An ignored member is a control, and it protected
            // one object but not a list of them.
            if (source is System.Collections.IEnumerable sequence
                && source is not string
                && CollectionShapeFor<TDest>.Shape is { } shape)
            {
                // Null when the source is not one the shape fills, such as a list of key value
                // pairs into a dictionary, which the core mapper does fill.
                return shape.Map(this, sequence) is { } filled ? (TDest)filled : source.MapTo<TDest>();
            }

            return MapResolved<TDest>(source, plan);
        }

        /// <summary>
        /// Maps one object once the configuration lookups for its pair have already been done.
        /// </summary>
        /// <remarks>
        /// Split out so a collection can do those lookups once instead of once per element. The
        /// element loop used to call back into the full entry point, paying a converter lookup, a
        /// collection-shape lookup, a type map lookup and a plan lookup for every item in the list.
        /// </remarks>
        private TDest? MapResolved<TDest>(object source, OverridePlan plan)
        {
            if (plan.Derived != null)
            {
                return (TDest?)plan.Derived(source, source.GetType());
            }

            // A pair with no configuration at all is exactly what the core mapper does. This used to
            // construct the destination and fill it in place, which returned 0 for a boxed 5 into an
            // int, skipped flattening, and left a struct at its default.
            if (plan.ByConvention)
            {
                return source.MapTo<TDest>();
            }

            if (typeof(TDest).IsValueType)
            {
                return MapValue<TDest>(source, plan);
            }

            if (plan.Routed != null)
            {
                if (Mapper.EndsStretch()) return MapRoutedStretch<TDest>(source, plan);
                return MapRouted<TDest>(source, plan);
            }

            CopyScope? copies = null;
            if (plan.CopiesOnce)
            {
                copies = _copyScope;
                if (copies != null && copies.TryGet(plan, source, typeof(TDest), out var known)) return (TDest)known;
            }

            var typeMap = plan.TypeMap;
            // 1. Create destination
            var factory = typeMap?.GetConstructorFactory();
            TDest? result;
            bool usedFactory = false;
            if (factory != null)
            {
                Mapper.ChargeBuilt();
                result = (TDest)factory(source);
                usedFactory = true;
            }
            else
            {
                var construct = Constructor<TDest>.Compiled;
                if (construct != null)
                {
                    result = construct();
                }
                else
                {
                    // Fall back to core Mapsicle for types without parameterless constructors
                    result = BuiltByCore<TDest>(source, plan);
                    if (result is null) return default;

                    // Apply overrides and hooks on the already-mapped result
                    typeMap?.GetBeforeMap()?.Invoke(source, result);
                    if (plan.Apply is Action<object, TDest> overrides)
                    {
                        overrides(source, result);
                    }
                    typeMap?.GetAfterMap()?.Invoke(source, result);
                    copies?.Add(plan, source, typeof(TDest), result);
                    return result;
                }
            }
            if (result is null) return default;

            // 2. BeforeMap on the empty/factory-created destination
            typeMap?.GetBeforeMap()?.Invoke(source, result);

            // 3. Core mapping (map properties into existing object)
            // Skip when factory was used — factory is expected to produce a fully initialized object
            if (!usedFactory)
            {
                if (plan.Convention != null)
                {
                    plan.Convention(source, result);
                }
                else
                {
                    source.Map(result);
                }
            }

            // 4. Custom overrides
            if (plan.Apply is Action<object, TDest> applyOverrides)
            {
                applyOverrides(source, result);
            }

            // 5. AfterMap
            typeMap?.GetAfterMap()?.Invoke(source, result);

            copies?.Add(plan, source, typeof(TDest), result);
            return result;
        }

        /// <summary>
        /// Maps into a value type.
        /// </summary>
        /// <remarks>
        /// A struct passed to the member pass, the override pass or a hook is a copy, so whatever
        /// they wrote was lost and <c>Map&lt;UserViewS&gt;(user)</c> came back all default for any
        /// pair with a <c>CreateMap</c>. The core builds the value, which also covers a struct
        /// filled through its constructor, and it is boxed once so the passes after it write to
        /// the instance that is returned.
        /// </remarks>
        private TDest? MapValue<TDest>(object source, OverridePlan plan)
        {
            var typeMap = plan.TypeMap;
            var factory = typeMap?.GetConstructorFactory();

            if (factory != null) Mapper.ChargeBuilt();
            object? boxed = factory != null ? factory(source)
                : plan.Whole != null ? plan.Whole(source)
                : source.MapTo<TDest>();
            if (boxed is null) return default;

            // The core filled every member by convention, so a value whose members could not be
            // mapped again through this mapper is not returned at all.
            var counted = plan.Routed != null;
            if (counted && !Mapper.IncrementDepth(source, plan)) return default;

            try
            {
                typeMap?.GetBeforeMap()?.Invoke(source, boxed);
                plan.Routed?.Invoke(source, boxed);

                if (plan.Apply is Action<object, object> overrides)
                {
                    overrides(source, boxed);
                }

                typeMap?.GetAfterMap()?.Invoke(source, boxed);

                return (TDest)boxed;
            }
            finally
            {
                if (counted) Mapper.DecrementDepth(source, plan);
            }
        }

        /// <summary>
        /// What the override pass has to do for one source/destination pair, worked out once.
        /// </summary>
        /// <remarks>
        /// Deciding whether any override applied used to walk every writable destination property
        /// and ask three case-insensitive dictionaries about each, on every single call. For a ten
        /// property DTO that is thirty string lookups to answer a question whose inputs are a type
        /// pair and a configuration. Measured at 269 ns per map on arm64, about a third of the gap
        /// to AutoMapper on a complex object.
        ///
        /// Applying them then wrote each member with <c>PropertyInfo.SetValue</c>, which boxes a
        /// value type and costs far more than the assignment it performs.
        ///
        /// Both are settled here once per pair per configuration version and reused. The version is
        /// the part that matters: configuration can legally change after a map has run, so a plan
        /// records the version it was built under and is rebuilt when that moves.
        /// </remarks>
        private sealed class OverridePlan
        {
            internal readonly int Version;
            internal readonly Delegate? Apply;

            /// <summary>The registered converter for this pair, if any.</summary>
            internal Func<object, object>? Converter;

            /// <summary>The type map for this pair, direct or polymorphic.</summary>
            internal ITypeMapConfiguration? TypeMap;

            /// <summary>Maps through a derived pair registered with <c>Include</c>, or null.</summary>
            internal Func<object, Type, object?>? Derived;

            /// <summary>Nothing configured touches this pair, so the core mapper does all of it.</summary>
            internal bool ByConvention;

            /// <summary>
            /// Members the override pass always writes, so the convention pass can skip them.
            /// </summary>
            /// <remarks>
            /// An ignored member and a custom-mapped one are both written unconditionally by the
            /// override pass, so resolving them by convention first is work thrown away. A member
            /// carrying only a condition is not here: when the condition holds, the value kept is
            /// the one convention produced.
            /// </remarks>
            internal readonly string[]? Skip;

            /// <summary>
            /// The convention pass for this pair, already resolved, already skipping Skip.
            /// </summary>
            internal readonly Action<object, object>? Convention;

            /// <summary>
            /// The member pass for a pair with a member that maps back through this mapper, or null.
            /// </summary>
            /// <remarks>
            /// It is the convention pass plus the members convention never maps, and it runs with
            /// the level counted, because it is the only pass that can lead back to its own source.
            /// </remarks>
            internal Action<object, object>? Routed;

            /// <summary>
            /// The core builds the destination, and <see cref="Routed"/> then maps only the members
            /// that go back through this mapper.
            /// </summary>
            internal bool BuiltByCore;

            /// <summary>
            /// Builds a destination with no parameterless constructor through its constructor,
            /// with each nested member the configuration reaches mapped through this mapper. Set
            /// only where the core would have built it, and counted as this level when it runs.
            /// </summary>
            internal Func<object, object?>? Constructed;

            /// <summary>
            /// Set when the source type can hold its own type again. <see cref="Routed"/> then
            /// refuses an instance this mapper is already mapping into the same destination type,
            /// instead of expanding it once more for every element of a collection on the way.
            /// </summary>
            internal object? Step;

            // The plan is handed over whole, as it is to CopyScope, so MapRouted holds nothing more.
            // A pair onto its own kind keeps one copy per source for the call, and a member that
            // points back finds that copy, so a cycle there ends without the instance check. The
            // check would also refuse what such a pair allows on purpose: mapping a source that is
            // still being mapped onto another destination from a hook, which makes that
            // destination its copy.
            internal bool Enter(object source) =>
                Step is null || CopiesOnce ? Mapper.IncrementDepth(source, this) : Mapper.IncrementDepth(source, Step, true);

            internal void Leave(object source)
            {
                if (Step is null || CopiesOnce) Mapper.DecrementDepth(source, this);
                else Mapper.DecrementDepth(source, Step, true);
            }

            /// <summary>The pair maps an instance onto its own kind. See <see cref="CopyScope"/>.</summary>
            internal bool CopiesOnce;

            /// <summary>What the copies made through this plan are kept by. See <see cref="CopyScope"/>.</summary>
            internal object CopiedFor = null!;

            /// <summary>
            /// Builds the whole destination through the core from the pair's source type, for a
            /// pair registered for a base class or an interface of the instance. Null when the pair
            /// is for the instance's own type and the core can be asked with the instance as it is.
            /// </summary>
            internal Func<object, object?>? Whole;

            /// <summary>The pairs that fit equally well, when the instance alone cannot pick one.</summary>
            internal ITypeMapConfiguration[]? Tied;

            internal OverridePlan(int version, Delegate? apply, string[]? skip, Action<object, object>? convention)
            {
                Version = version;
                Apply = apply;
                Skip = skip;
                Convention = convention;
            }

            internal OverridePlan Copy() => (OverridePlan)MemberwiseClone();
        }

        private readonly ConcurrentDictionary<(Type, Type), OverridePlan> _overridePlans = new();
        private readonly ConcurrentDictionary<(Type, Type, ITypeMapConfiguration), OverridePlan> _overridePlansByPair = new();
        private readonly ConcurrentDictionary<(Type, Type, ITypeMapConfiguration), OverridePlan> _overridePlansByNamedPair = new();
        private readonly ConcurrentDictionary<ITypeMapConfiguration, object> _copiesOfNamedPair = new();

        /// <summary>
        /// What the copies made through a pair are kept by when the type the caller named picked
        /// that pair from several that fit.
        /// </summary>
        /// <remarks>
        /// Copies are kept by mapper, source and destination type, which says which pair made
        /// them only while the instance alone decides the pair. One owner in a member declared
        /// as its class and in another declared as its interface goes through two pairs, and the
        /// second member received the copy the first pair had made, a member the second pair
        /// ignores included.
        /// </remarks>
        private object CopiesOfNamedPair(ITypeMapConfiguration pair) =>
            _copiesOfNamedPair.GetOrAdd(pair, static _ => new object());

        /// <param name="sourceType">The type of the instance being mapped.</param>
        /// <param name="named">
        /// The type the caller named as the source: <c>TSource</c>, or what a member or a
        /// collection is declared to hold. It settles a tie and nothing else.
        /// </param>
        private OverridePlan GetPlan<TDest>(Type sourceType, Type? named = null)
        {
            var plan = PlanOrTie<TDest>(sourceType);
            return plan.Tied is null ? plan : Untie<TDest>(plan, sourceType, named);
        }

        private OverridePlan Untie<TDest>(OverridePlan tied, Type sourceType, Type? named)
        {
            var pair = PairNamed(tied.Tied!, named, sourceType, typeof(TDest));
            var key = (sourceType, typeof(TDest), pair);

            if (!_overridePlansByNamedPair.TryGetValue(key, out var plan) || plan.Version != tied.Version)
            {
                plan = PlanFor<TDest>(tied.Version, sourceType, null, pair);
                plan.CopiedFor = CopiesOfNamedPair(pair);
                _overridePlansByNamedPair[key] = plan;
            }

            return plan;
        }

        /// <summary>The plan for a pair, or a plan that only lists the pairs that tie for it.</summary>
        private OverridePlan PlanOrTie<TDest>(Type sourceType)
        {
            var key = (sourceType, typeof(TDest));
            var version = _config.Version;

            if (_overridePlans.TryGetValue(key, out var existing) && existing.Version == version)
            {
                return existing;
            }

            var destType = typeof(TDest);
            var converter = _config.GetTypeConverter(sourceType, destType);
            var choice = ChoosePair(sourceType, destType, ontoExisting: false);

            // A converter replaces the whole mapping and a collection is mapped by its elements,
            // so neither has a pair to choose.
            var plan = choice.Tied != null && converter is null && CollectionShape.Of(destType) is null
                ? new OverridePlan(version, null, null, null) { Tied = choice.Tied }
                : PlanFor<TDest>(version, sourceType, converter, choice.Pair);

            _overridePlans[key] = plan;
            return plan;
        }

        private OverridePlan PlanFor<TDest>(
            int version, Type sourceType, Func<object, object>? converter, ITypeMapConfiguration? typeMap)
        {
            var destType = typeof(TDest);

            OverridePlan plan;
            if (converter != null || CollectionShape.Of(destType) != null)
            {
                // A converter replaces the whole mapping, or the destination is a collection and
                // the elements are what carry a plan.
                plan = new OverridePlan(version, null, null, null);
            }
            else if (typeMap != null && typeMap.DestinationType != destType && destType.IsAssignableFrom(typeMap.DestinationType))
            {
                // The source matched a pair registered with Include. The base destination used to be
                // built and filled from the derived map, so a Dog came back as an AnimalDto, and a
                // derived AfterMap threw InvalidCastException casting that AnimalDto to a DogDto.
                plan = new OverridePlan(version, null, null, null) { Derived = DerivedDispatch(typeMap) };
            }
            else if (typeMap != null && typeMap.SourceType != sourceType)
            {
                // The pair is registered for a base class or an interface of the instance, so it
                // speaks for the members of that type and no others. Planning for the instance
                // copied User.Password through CreateMap<Person, View>(), and read nothing through
                // a pair on an interface the instance implements explicitly.
                var ownKey = (typeMap.SourceType, destType, typeMap);
                if (!_overridePlansByPair.TryGetValue(ownKey, out var own) || own.Version != version)
                {
                    own = PlanFor<TDest>(version, typeMap.SourceType, null, typeMap);
                    _overridePlansByPair[ownKey] = own;
                }

                plan = own.Copy();

                // Where the core builds the destination it has to be told the same thing.
                if (own.BuiltByCore || destType.IsValueType || Constructor<TDest>.Compiled is null)
                {
                    plan.Whole = CoreMapFrom<TDest>(typeMap.SourceType);
                }
            }
            else
            {
                var memberConverters = MemberConverters(sourceType, destType);
                var routes = typeMap?.GetConstructorFactory() is null ? RoutesFor(sourceType, destType) : null;

                if (typeMap is null && memberConverters is null && routes is null)
                {
                    plan = new OverridePlan(version, null, null, null) { ByConvention = true };
                }
                else if (routes is null)
                {
                    var skip = UnconditionallyOverwritten<TDest>(typeMap, memberConverters);
                    plan = new OverridePlan(
                        version,
                        OverridesFor<TDest>(typeMap, memberConverters, null),
                        skip,
                        destType.IsValueType ? null : Mapper.GetInPlaceMapper(sourceType, destType, skip));
                }
                else
                {
                    plan = RoutedPlan<TDest>(version, sourceType, typeMap, memberConverters, routes);
                }
            }

            plan.Converter = converter;
            plan.TypeMap = typeMap;
            plan.CopiesOnce = CopiesOnceFor(typeMap, sourceType, destType);
            plan.CopiedFor = this;
            return plan;
        }

        /// <summary>
        /// The core's typed map from one source type, for a destination only the core can build.
        /// </summary>
        private static Func<object, object?> CoreMapFrom<TDest>(Type sourceType)
        {
            MethodInfo? typed = null;
            foreach (var method in typeof(Mapper).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != nameof(Mapper.MapTo) || !method.IsGenericMethodDefinition) continue;

                var arguments = method.GetGenericArguments();
                var parameters = method.GetParameters();
                if (arguments.Length == 2 && parameters.Length == 1 && parameters[0].ParameterType == arguments[0])
                {
                    typed = method.MakeGenericMethod(sourceType, typeof(TDest));
                    break;
                }
            }

            var source = Expression.Parameter(typeof(object), "s");
            var call = Expression.Call(typed!, Expression.Convert(source, sourceType));
            return Expression.Lambda<Func<object, object?>>(Expression.Convert(call, typeof(object)), source).Compile();
        }

        private Func<object, Type, object?> DerivedDispatch(ITypeMapConfiguration included)
        {
            var call = Activator.CreateInstance(
                typeof(DerivedCall<>).MakeGenericType(included.DestinationType), this, included.SourceType)!;

            return (Func<object, Type, object?>)Delegate.CreateDelegate(
                typeof(Func<object, Type, object?>), call, call.GetType().GetMethod(nameof(DerivedCall<object>.Map))!);
        }

        /// <summary>
        /// Maps an instance to the destination type of the pair an <c>Include</c> led to.
        /// </summary>
        /// <remarks>
        /// The pair is chosen again for that destination type, and the source type of the
        /// included pair goes with the call as the type the caller named. Without it, two
        /// included pairs that fit the instance equally were a tie nothing settled, and
        /// <c>Map&lt;TSource, TDest&gt;</c> threw although TSource had already picked one.
        /// </remarks>
        private sealed class DerivedCall<TDerived>
        {
            private readonly FluentMapper _mapper;
            private readonly Type _named;

            public DerivedCall(FluentMapper mapper, Type named)
            {
                _mapper = mapper;
                _named = named;
            }

            public object? Map(object source, Type sourceType)
            {
                var plan = _mapper.GetPlan<TDerived>(sourceType, _named);

                return LeavesItsLevelUncounted(plan)
                    ? _mapper.MapCounted<TDerived>(source, sourceType, plan)
                    : _mapper.MapInternal<TDerived>(source, sourceType, plan);
            }
        }

        /// <summary>
        /// Whether a map through the plan can lead back to itself without a level of depth
        /// being counted: a pair built by a <c>ConstructUsing</c> factory.
        /// </summary>
        /// <remarks>
        /// A routed plan counts its own level, an included pair is counted where it lands, and a
        /// converter is the caller's code. A pair with a factory is never routed, however many
        /// of its members reach the configuration. Any other pair that is not routed has no
        /// such member, and where the core builds its destination the core counts the instance
        /// itself: counted here first, the instance was already on the path past the depth
        /// ceiling, the core took it for a cycle, and a record or a struct came back empty.
        /// </remarks>
        private static bool LeavesItsLevelUncounted(OverridePlan plan) =>
            plan.Routed is null && plan.Derived is null && plan.Converter is null
            && plan.TypeMap?.GetConstructorFactory() != null;

        /// <summary>
        /// <see cref="MapInternal{TDest}"/> under one counted level of depth, for a plan that
        /// counts none and is reached from the override pass of another.
        /// </summary>
        /// <remarks>
        /// A member with a converter for its declared type maps the instance it holds through
        /// the pair for that instance. A pair with a <c>ConstructUsing</c> is not routed and
        /// counted no level, so a node whose member held the node itself, or a long enough
        /// chain, ran until the stack was gone and took the process with it.
        /// </remarks>
        private TDest? MapCounted<TDest>(object source, Type sourceType, OverridePlan plan)
        {
            if (!Mapper.IncrementDepth(source, plan)) return default;

            try
            {
                return MapInternal<TDest>(source, sourceType, plan);
            }
            finally
            {
                Mapper.DecrementDepth(source, plan);
            }
        }

        /// <summary>
        /// The destination members the override pass writes no matter what the source says.
        /// </summary>
        private static string[]? UnconditionallyOverwritten<TDest>(
            ITypeMapConfiguration? typeMap, Dictionary<string, Func<object, object?>>? memberConverters)
        {
            List<string>? names = null;

            foreach (var destProp in typeof(TDest).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!destProp.CanWrite) continue;

                // A condition decides between the convention value and the default, so the
                // convention value still has to exist.
                if (typeMap?.GetCondition(destProp.Name) != null) continue;

                if (typeMap?.IsIgnored(destProp.Name) == true || ResolverFor(typeMap, memberConverters, destProp.Name) != null)
                {
                    (names ??= new List<string>()).Add(destProp.Name);
                }
            }

            return names?.ToArray();
        }

        /// <summary>
        /// The override action for a pair, in the shape its destination needs: typed for a
        /// reference type, and over the box for a value type, which a typed action would copy.
        /// </summary>
        private static Delegate? OverridesFor<TDest>(
            ITypeMapConfiguration? typeMap, Dictionary<string, Func<object, object?>>? memberConverters, HashSet<string>? decided) =>
            typeof(TDest).IsValueType
                ? BuildBoxedOverrideAction(typeof(TDest), typeMap, memberConverters, decided)
                : BuildOverrideAction<TDest>(typeMap, memberConverters, decided);

        /// <summary>
        /// Builds the override action, or null when no member on this pair has one.
        /// </summary>
        /// <param name="typeMap">The pair's configuration, if it has one.</param>
        /// <param name="memberConverters">Registered converters that apply to members of the pair.</param>
        /// <param name="decided">Members whose condition an earlier pass has already acted on.</param>
        private static Action<object, TDest>? BuildOverrideAction<TDest>(
            ITypeMapConfiguration? typeMap, Dictionary<string, Func<object, object?>>? memberConverters, HashSet<string>? decided)
        {
            var destProps = typeof(TDest).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            var actions = new List<Action<object, TDest>>();

            foreach (var destProp in destProps)
            {
                if (!destProp.CanWrite) continue;
                if (decided != null && decided.Contains(destProp.Name)) continue;

                if (typeMap?.IsIgnored(destProp.Name) == true)
                {
                    var setIgnored = CompileSetter<TDest>(destProp);
                    var ignoredDefault = GetDefault(destProp.PropertyType);
                    actions.Add((s, d) => setIgnored(d, ignoredDefault));
                    continue;
                }

                var condition = typeMap?.GetCondition(destProp.Name);
                var customMapping = ResolverFor(typeMap, memberConverters, destProp.Name);

                if (condition is null && customMapping is null) continue;

                var set = CompileSetter<TDest>(destProp);
                var defaultValue = GetDefault(destProp.PropertyType);

                if (condition != null && customMapping != null)
                {
                    actions.Add((s, d) => set(d, condition(s) ? customMapping(s) : defaultValue));
                }
                else if (condition != null)
                {
                    actions.Add((s, d) => { if (!condition(s)) set(d, defaultValue); });
                }
                else
                {
                    actions.Add((s, d) => set(d, customMapping!(s)));
                }
            }

            if (actions.Count == 0) return null;
            if (actions.Count == 1) return actions[0];

            var steps = actions.ToArray();
            return (s, d) =>
            {
                for (var i = 0; i < steps.Length; i++) steps[i](s, d);
            };
        }

        /// <summary>
        /// The same overrides as <see cref="BuildOverrideAction{TDest}"/>, written to a boxed value.
        /// </summary>
        private static Action<object, object>? BuildBoxedOverrideAction(
            Type destType, ITypeMapConfiguration? typeMap, Dictionary<string, Func<object, object?>>? memberConverters,
            HashSet<string>? decided)
        {
            var actions = new List<Action<object, object>>();

            foreach (var destProp in destType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!destProp.CanWrite) continue;
                if (decided != null && decided.Contains(destProp.Name)) continue;

                var ignored = typeMap?.IsIgnored(destProp.Name) == true;
                var condition = ignored ? null : typeMap?.GetCondition(destProp.Name);
                var customMapping = ignored ? null : ResolverFor(typeMap, memberConverters, destProp.Name);

                if (!ignored && condition is null && customMapping is null) continue;

                var set = CompileSetter(destType, destProp);
                var defaultValue = GetDefault(destProp.PropertyType);

                if (ignored)
                {
                    actions.Add((s, d) => set(d, defaultValue));
                }
                else if (condition != null && customMapping != null)
                {
                    actions.Add((s, d) => set(d, condition(s) ? customMapping(s) : defaultValue));
                }
                else if (condition != null)
                {
                    actions.Add((s, d) => { if (!condition(s)) set(d, defaultValue); });
                }
                else
                {
                    actions.Add((s, d) => set(d, customMapping!(s)));
                }
            }

            return Combine(actions);
        }

        /// <summary>
        /// Compiles an assignment to one property, standing in for PropertyInfo.SetValue.
        /// </summary>
        /// <remarks>
        /// A null assigned to a value type member has to land as the default rather than throw,
        /// because that is what SetValue does: a custom mapping returning null for an int property
        /// wrote 0 and raised nothing. A bare Convert to int would throw a NullReferenceException
        /// from inside a lambda_method frame instead, which is both a behaviour change and one of
        /// the least legible stack traces this library can produce.
        /// </remarks>
        private static Action<TDest, object?> CompileSetter<TDest>(PropertyInfo prop)
        {
            var dest = Expression.Parameter(typeof(TDest), "d");
            var value = Expression.Parameter(typeof(object), "v");

            Expression converted = Expression.Convert(value, prop.PropertyType);
            if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) is null)
            {
                converted = Expression.Condition(
                    Expression.ReferenceEqual(value, Expression.Constant(null, typeof(object))),
                    Expression.Default(prop.PropertyType),
                    converted);
            }

            var body = Expression.Assign(Expression.Property(dest, prop), converted);
            return Expression.Lambda<Action<TDest, object?>>(body, dest, value).Compile();
        }

        /// <summary>The same setter as <see cref="CompileSetter{TDest}"/>, over an untyped destination.</summary>
        private static Action<object, object?> CompileSetter(Type destType, PropertyInfo prop)
        {
            var dest = Expression.Parameter(typeof(object), "d");
            var value = Expression.Parameter(typeof(object), "v");

            Expression converted = Expression.Convert(value, prop.PropertyType);
            if (prop.PropertyType.IsValueType && Nullable.GetUnderlyingType(prop.PropertyType) is null)
            {
                converted = Expression.Condition(
                    Expression.ReferenceEqual(value, Expression.Constant(null, typeof(object))),
                    Expression.Default(prop.PropertyType),
                    converted);
            }

            var typedDest = destType.IsValueType
                ? Expression.Unbox(dest, destType)
                : (Expression)Expression.Convert(dest, destType);

            var body = Expression.Assign(Expression.Property(typedDest, prop), converted);
            return Expression.Lambda<Action<object, object?>>(body, dest, value).Compile();
        }

        /// <summary>
        /// A compiled parameterless constructor, or null when the type has none.
        /// </summary>
        /// <remarks>
        /// This was <c>Activator.CreateInstance&lt;TDest&gt;()</c> inside a try/catch, with the
        /// catch doubling as the detection of a type that cannot be constructed that way. Measured
        /// at 37.2 ns against roughly 5 for a compiled new, and using an exception as a type test
        /// meant the cold path for such a type threw and caught on the way to its answer. Asking
        /// for the constructor up front answers the same question without raising anything.
        /// </remarks>
        private static class Constructor<TDest>
        {
            internal static readonly Func<TDest>? Compiled = Build();

            private static Func<TDest>? Build()
            {
                var type = typeof(TDest);
                if (!type.IsValueType && type.GetConstructor(Type.EmptyTypes) is null) return null;
                if (type.IsAbstract || type.IsInterface) return null;

                try
                {
                    return Expression.Lambda<Func<TDest>>(Mapper.Charged(Expression.New(type))).Compile();
                }
                catch
                {
                    return null;
                }
            }
        }

        /// <summary>
        /// A destination type that holds many elements, and how to fill it.
        /// </summary>
        /// <remarks>
        /// Resolved once per destination type. The element mapping itself goes back through the
        /// single-object path, so a collection and one object cannot disagree about what the
        /// configuration says: there is one implementation of that and this is not a second one.
        /// </remarks>
        /// <summary>
        /// The collection shape for one destination type, resolved by the runtime once.
        /// </summary>
        /// <remarks>
        /// A static field on a closed generic rather than a dictionary lookup, because every map
        /// of every kind asks this question and the answer for a given destination never changes.
        /// </remarks>
        private static class CollectionShapeFor<TDest>
        {
            internal static readonly CollectionShape? Shape = CollectionShape.Of(typeof(TDest));
        }

        private sealed class CollectionShape
        {
            private static readonly ConcurrentDictionary<Type, CollectionShape?> Shapes = new();

            private readonly Func<FluentMapper, System.Collections.IEnumerable, Type?, bool, object?> _map;

            private CollectionShape(Func<FluentMapper, System.Collections.IEnumerable, Type?, bool, object?> map, Type builds)
            {
                _map = map;
                Builds = builds;
            }

            /// <summary>The concrete type this shape builds: a list, an array, a HashSet or a Dictionary.</summary>
            internal Type Builds { get; }

            /// <summary>The filled collection, or null when the source is not a shape this fills.</summary>
            /// <param name="mapper">The mapper the elements go through.</param>
            /// <param name="source">The collection to read.</param>
            /// <param name="declared">What the holder of the collection declares it as, when that is not its own type.</param>
            /// <param name="keepUnpaired">
            /// Puts an element no pair or converter applies to into the result as it is, instead of
            /// a copy made by convention. For a member the convention pass would hand over whole.
            /// </param>
            internal object? Map(FluentMapper mapper, System.Collections.IEnumerable source, Type? declared = null, bool keepUnpaired = false) =>
                _map(mapper, source, declared, keepUnpaired);

            internal static CollectionShape? Of(Type destType) => Shapes.GetOrAdd(destType, Build);

            private static CollectionShape? Build(Type destType)
            {
                if (destType == typeof(string)) return null;

                // A HashSet or a Dictionary destination was not a shape here, so it went down the
                // single-object path and came back empty. Sending it to the core mapper instead would
                // fill it but skip this configuration, and an Ignore on the element pair would stop
                // protecting anything, so both are filled element by element like a list.
                Type? elementType = null;
                var asArray = false;
                var asSet = false;

                if (destType.IsArray && destType.GetArrayRank() == 1)
                {
                    elementType = destType.GetElementType();
                    asArray = true;
                }
                else if (destType.IsGenericType)
                {
                    var definition = destType.GetGenericTypeDefinition();
                    if (definition == typeof(Dictionary<,>)
                        || definition == typeof(IDictionary<,>)
                        || definition == typeof(IReadOnlyDictionary<,>))
                    {
                        var dictionaryBuilder = typeof(CollectionShape)
                            .GetMethod(nameof(BuildDictionaryFor), BindingFlags.NonPublic | BindingFlags.Static)!
                            .MakeGenericMethod(destType.GetGenericArguments());

                        return (CollectionShape)dictionaryBuilder.Invoke(null, null)!;
                    }

                    if (definition == typeof(HashSet<>) || definition == typeof(ISet<>))
                    {
                        elementType = destType.GetGenericArguments()[0];
                        asSet = true;
                    }
                    else if (definition == typeof(List<>)
                        || definition == typeof(IEnumerable<>)
                        || definition == typeof(ICollection<>)
                        || definition == typeof(IList<>)
                        || definition == typeof(IReadOnlyCollection<>)
                        || definition == typeof(IReadOnlyList<>))
                    {
                        elementType = destType.GetGenericArguments()[0];
                    }
                }

                if (elementType is null) return null;

                var builder = typeof(CollectionShape)
                    .GetMethod(nameof(BuildFor), BindingFlags.NonPublic | BindingFlags.Static)!
                    .MakeGenericMethod(elementType);

                return (CollectionShape)builder.Invoke(null, new object[] { asArray, asSet })!;
            }

            private static CollectionShape BuildFor<TElement>(bool asArray, bool asSet)
            {
                if (asArray)
                {
                    return new CollectionShape(
                        static (mapper, source, declared, keep) => Collect<TElement>(mapper, source, declared, keep).ToArray(),
                        typeof(TElement[]));
                }
                if (asSet)
                {
                    // The source set's comparer is kept. A set built with the default one stopped
                    // finding what a case-insensitive or custom comparer had found.
                    return new CollectionShape(
                        static (mapper, source, declared, keep) => new HashSet<TElement>(
                            Collect<TElement>(mapper, source, declared, keep), (source as HashSet<TElement>)?.Comparer),
                        typeof(HashSet<TElement>));
                }
                return new CollectionShape(
                    static (mapper, source, declared, keep) => Collect<TElement>(mapper, source, declared, keep),
                    typeof(List<TElement>));
            }

            // A dictionary is not covariant in its values, so its own type is all there is to ask.
            private static CollectionShape BuildDictionaryFor<TKey, TValue>() where TKey : notnull =>
                new CollectionShape(
                    static (mapper, source, _, keep) =>
                        source is System.Collections.IDictionary dictionary ? Fill<TKey, TValue>(mapper, dictionary, keep) : null,
                    typeof(Dictionary<TKey, TValue>));

            private static Dictionary<TKey, TValue> Fill<TKey, TValue>(FluentMapper mapper, System.Collections.IDictionary source, bool keepUnpaired)
                where TKey : notnull
            {
                // The source dictionary's comparer is kept, so a case-insensitive one still finds
                // "ROOT" after the map.
                var result = new Dictionary<TKey, TValue>(source.Count, (source as Dictionary<TKey, TValue>)?.Comparer);

                // A key goes through the pair or converter that applies to it, as a value does. It
                // used to be handed over as it was whenever it already had the key type, so an
                // Admin used as a key kept the password its pair ignores.
                Type? keyResolvedFor = null;
                OverridePlan? keyPlan = null;

                // An entry is counted when nothing built was counted for it, settled once its map
                // has returned: the previous one here, the last one after the loop.
                var settle = false;
                var mark = 0;
                foreach (System.Collections.DictionaryEntry entry in source)
                {
                    if (settle) Mapper.ChargeUnbuilt(mark);
                    settle = true;
                    mark = Mapper.ChargeMark;
                    var keyType = entry.Key.GetType();
                    if (!ReferenceEquals(keyType, keyResolvedFor))
                    {
                        keyResolvedFor = keyType;
                        keyPlan = mapper.PlanOrTie<TKey>(keyType);
                        if (keyPlan.Tied != null) keyPlan = mapper.Untie<TKey>(keyPlan, keyType, DeclaredArgument(source.GetType(), 0));
                    }

                    var keyPaired = keyPlan!.Converter != null || keyPlan.TypeMap != null;
                    var key = !keyPaired && entry.Key is TKey same ? same : mapper.MapInternal<TKey>(entry.Key, keyType, keyPlan);
                    if (key is null) continue;

                    // Two keys the source tells apart can map to one the destination does not, a
                    // record with fewer members for instance. The second used to replace the
                    // first without a word. Asked of every key: one with no pair can equal one
                    // a pair has mapped.
                    if (result.ContainsKey(key))
                    {
                        throw new InvalidOperationException(
                            $"Two keys of the source dictionary map to the same {typeof(TKey).Name} key in " +
                            $"Dictionary<{typeof(TKey).Name}, {typeof(TValue).Name}>, so one entry would replace the other.");
                    }

                    if (entry.Value is null)
                    {
                        result[key] = default!;
                        continue;
                    }

                    var valueType = entry.Value.GetType();
                    var plan = mapper.PlanOrTie<TValue>(valueType);
                    if (plan.Tied != null) plan = mapper.Untie<TValue>(plan, valueType, DeclaredArgument(source.GetType(), 1));

                    result[key] = keepUnpaired && plan.Converter is null && plan.TypeMap is null && entry.Value is TValue kept
                        ? kept
                        : mapper.MapInternal<TValue>(entry.Value, valueType, plan)!;
                }

                if (settle) Mapper.ChargeUnbuilt(mark);
                return result;
            }

            /// <summary>The key (0) or value (1) type the dictionary declares.</summary>
            private static Type? DeclaredArgument(Type dictionaryType, int index)
            {
                foreach (var contract in dictionaryType.GetInterfaces())
                {
                    if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IDictionary<,>))
                    {
                        return contract.GetGenericArguments()[index];
                    }
                }

                return null;
            }

            private static List<TElement> Collect<TElement>(FluentMapper mapper, System.Collections.IEnumerable source, Type? declared, bool keepUnpaired)
            {
                var result = source is System.Collections.ICollection sized
                    ? new List<TElement>(sized.Count)
                    : new List<TElement>();

                // The configuration for a pair does not change between two elements of one list,
                // so it is looked up when the first element's runtime type is seen and reused
                // while that holds. A list declared List<Animal> may hold a Dog and then a Cat,
                // so the type is still checked per element and an odd one out goes the long way.
                Type? resolvedFor = null;
                OverridePlan? plan = null;

                // A List<T> or an array is read by index. Enumerating either through the
                // non-generic interface allocates an enumerator, 40 bytes for a list, on every
                // collection mapped, and nested collections now come through here too.
                if (source is System.Collections.IList indexed && IsListOrVector(source))
                {
                    for (var i = 0; i < indexed.Count; i++) Append(indexed[i]);
                }
                else
                {
                    foreach (var item in source) Append(item);
                }

                return result;

                // An element is counted when nothing built was counted for it, so one object costs one.
                void Append(object? item)
                {
                    var mark = Mapper.ChargeMark;
                    AppendOne(item);
                    Mapper.ChargeUnbuilt(mark);
                }

                void AppendOne(object? item)
                {
                    if (item is null)
                    {
                        result.Add(default!);
                        return;
                    }

                    var itemType = item.GetType();

                    if (!ReferenceEquals(itemType, resolvedFor))
                    {
                        resolvedFor = itemType;
                        plan = mapper.PlanOrTie<TElement>(itemType);

                        // Two pairs fit this element equally. What the source collection is
                        // declared to hold is the type the caller named.
                        if (plan.Tied != null)
                        {
                            plan = mapper.Untie<TElement>(plan, itemType, ElementNamed(plan.Tied, source.GetType(), declared));
                        }
                    }

                    // A converter replaces the whole mapping, and an element that is itself a
                    // collection is not a shape this loop resolves, so both go back through the
                    // entry point.
                    if (keepUnpaired && plan!.Converter is null && plan.TypeMap is null && item is TElement kept)
                    {
                        result.Add(kept);
                        return;
                    }

                    result.Add(plan!.Converter != null || CollectionShapeFor<TElement>.Shape != null
                        ? mapper.MapInternal<TElement>(item, itemType)!
                        : mapper.MapResolved<TElement>(item, plan)!);
                }
            }

            /// <summary>
            /// The element type that settles a tie: the collection's own when a tied pair is
            /// registered for it, otherwise the one its holder declares.
            /// </summary>
            /// <remarks>
            /// An <c>Owner[]</c> in a member declared <c>Member[]</c> has Owner for its own
            /// element type, which names neither a pair for Member nor one for an interface.
            /// </remarks>
            private static Type? ElementNamed(ITypeMapConfiguration[] tied, Type held, Type? declared)
            {
                var own = PropertyConversion.ElementTypeOf(held);
                if (declared is null) return own;

                foreach (var pair in tied)
                {
                    if (pair.SourceType == own) return own;
                }

                return PropertyConversion.ElementTypeOf(declared) ?? own;
            }

            private static bool IsListOrVector(object source)
            {
                // Zero-based only. An array that starts at one has one rank too, and reading it
                // from index zero threw IndexOutOfRangeException where enumerating it had mapped it.
                if (source is Array array) return array.Rank == 1 && array.GetLowerBound(0) == 0;

                var type = source.GetType();
                return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);
            }
        }

        #region Nested configuration

        /// <summary>
        /// Maps a pair that has a member mapping back through this mapper.
        /// </summary>
        /// <remarks>
        /// The convention pass belongs to the core, and the core maps a nested object with its own
        /// static mapper, which has never heard of this configuration. So an <c>Ignore</c> on the
        /// user pair kept a password out of <c>Map&lt;UserView&gt;(user)</c> and copied it into
        /// <c>Map&lt;OrderView&gt;(order).Customer</c>, and into every element of
        /// <c>order.Watchers</c>. The member pass here is compiled with this mapper's nested call
        /// instead, so a nested pair is mapped exactly as it would be at the top level.
        ///
        /// The level is counted with the core's own counter, because this is the one pass that can
        /// lead back to its own source. Order to Customer to Orders used to stop inside the core,
        /// and it now never leaves this mapper, so without the count it would not stop at all.
        /// </remarks>
        // Kept out of line. MapRouted is one frame of every level of a nested chain, and what it
        // holds on the stack decides how deep a chain maps before the guard stops it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static TDest? BuiltByCore<TDest>(object source, OverridePlan plan) =>
            plan.Whole != null ? (TDest?)plan.Whole(source) : source.MapTo<TDest>();

        /// <summary>
        /// Builds the destination through its constructor, with the source marked as under
        /// construction while the arguments are mapped.
        /// </summary>
        /// <remarks>
        /// The copy is recorded only once the constructor returns, so an argument that leads back
        /// to the source found no copy and started another, and that one another, down to
        /// MaxDepth. A list that held its owner k times made k to the MaxDepth copies.
        /// </remarks>
        // Kept out of line, for the same reason as BuiltByCore.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static TDest? Construct<TDest>(object source, OverridePlan plan, CopyScope? copies)
        {
            // A constructor that throws has no copy for MapRouted to take back, so the copies made
            // while its arguments were mapped are taken back here. Left in place, a hook that
            // caught the failure and mapped the source again got those copies, mapped from the
            // source as it was before the hook changed it.
            var scope = _copyScope;
            var mark = scope?.Recorded ?? 0;
            var built = false;

            copies?.StartConstructing(plan, source, typeof(TDest));
            try
            {
                var result = (TDest?)plan.Constructed!(source);
                built = true;
                return result;
            }
            finally
            {
                copies?.EndConstructing(plan, source, typeof(TDest));
                if (!built) scope?.TakeBackAfter(mark);
            }
        }

        /// <summary>One level that throws a limit afresh. See <see cref="Mapper.RunStretch"/>.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private TDest? MapRoutedStretch<TDest>(object source, OverridePlan plan)
        {
            CallStoppedException stopped;
            try
            {
                return MapRouted<TDest>(source, plan);
            }
            catch (CallStoppedException hit)
            {
                stopped = hit;
            }

            throw stopped;
        }

        private TDest? MapRouted<TDest>(object source, OverridePlan plan)
        {
            var typeMap = plan.TypeMap;
            TDest? result = default;

            CopyScope? copies = null;
            if (plan.CopiesOnce)
            {
                copies = _copyScope;
                if (copies != null && copies.TryGet(plan, source, typeof(TDest), out var known)) return (TDest)known;

                // Met again while its constructor arguments are still being mapped, before there
                // is a copy to hand out: a back-reference, left null as one is elsewhere.
                if (copies != null && copies.IsConstructing(plan, source, typeof(TDest))) return default;
            }

            // The core counts its own level while it builds the destination, so it has to finish
            // before this level is counted. Counting first would show the core an instance that is
            // already on the path, and past the ceiling it would take that for a cycle.
            if (plan.BuiltByCore && plan.Constructed is null)
            {
                result = BuiltByCore<TDest>(source, plan);
                if (result is null) return default;
            }

            if (!plan.Enter(source)) return default;

            try
            {
                // Built here and not by the core, so the level is counted while the constructor's
                // members are mapped, and a cycle in the source stops.
                if (plan.Constructed != null)
                {
                    result = Construct<TDest>(source, plan, copies);
                    if (result is null) return default;
                }
                else if (!plan.BuiltByCore)
                {
                    result = Constructor<TDest>.Compiled!();
                    if (result is null) return default;
                }

                // Before any member is mapped, so a member that points back at this source finds
                // this copy rather than starting another.
                copies?.Add(plan, source, typeof(TDest), result!);

                typeMap?.GetBeforeMap()?.Invoke(source, result!);
                plan.Routed!(source, result!);

                if (plan.Apply is Action<object, TDest> overrides)
                {
                    overrides(source, result!);
                }

                typeMap?.GetAfterMap()?.Invoke(source, result!);

                // Finished, so the copy stays for the rest of the call.
                copies = null;
                return result;
            }
            finally
            {
                // Still set when the map left by exception, and the copy it recorded is taken back.
                copies?.Undo(plan, source, typeof(TDest), result);

                plan.Leave(source);
            }
        }

        private OverridePlan RoutedPlan<TDest>(
            int version, Type sourceType, ITypeMapConfiguration? typeMap,
            Dictionary<string, Func<object, object?>>? memberConverters, NestedRoutes routes)
        {
            var destType = typeof(TDest);
            var skip = UnconditionallyOverwritten<TDest>(typeMap, memberConverters);
            var handled = skip is null ? new List<string>() : new List<string>(skip);
            var passes = new List<Action<object, object>>();

            // The core builds what cannot be constructed empty and filled in place: a type with no
            // parameterless constructor, and a collection class nothing configures, which the core
            // fills through its IEnumerable<T> constructor where the in-place pass would leave it
            // empty. A value type is always built by the core (see MapValue).
            var unconfigured = typeMap is null && memberConverters is null;
            var builtByCore = Constructor<TDest>.Compiled is null
                || (unconfigured && typeof(System.Collections.IEnumerable).IsAssignableFrom(destType));

            // A destination with no parameterless constructor, a record for instance, is built
            // through its constructor with this mapper's nested call. It used to be built whole by
            // the core, nested members by convention, and the members the configuration reaches
            // were then mapped again: each level of a chain of records built everything below it
            // twice and threw one away, 80,600 reads of one source property for 400 levels.
            HashSet<string>? populated = null;
            var constructed = builtByCore && Constructor<TDest>.Compiled is null && !destType.IsValueType
                ? Mapper.BuildConstructingMapper(sourceType, destType, NestedCall, ConstructedMemberRule)
                : null;

            var decided = ConditionalPasses(sourceType, destType, typeMap, memberConverters, routes, handled, passes);

            if (routes.Members != null)
            {
                foreach (var member in routes.Members)
                {
                    if (handled.Contains(member.Key, StringComparer.OrdinalIgnoreCase)) continue;

                    handled.Add(member.Key);
                    passes.Add(member.Value);
                }
            }

            if (!builtByCore)
            {
                passes.Insert(0, ConventionFor(sourceType, destType, handled, routes));
            }
            else if (routes.Hooked != null)
            {
                // The core has already filled every member, so only the ones that have to go back
                // through this mapper are mapped again. Where this mapper built the destination,
                // that is a member construction did not give this mapper's value to: a
                // constructor taking string child leaves a ChildDto Child for this pass.
                var again = routes.Hooked
                    .Where(name => !handled.Contains(name, StringComparer.OrdinalIgnoreCase) && populated?.Contains(name) != true)
                    .ToList();
                if (again.Count > 0)
                {
                    passes.Insert(0, ConventionFor(sourceType, destType, EveryMemberBut(destType, again), routes));
                }
            }

            var routed = Combine(passes);

            // The constructor maps the members this plan is for, and nothing is left to do after
            // it. The plan still has to go the routed way, or the core would build it instead.
            if (constructed != null) routed ??= static (_, _) => { };

            return new OverridePlan(
                version,
                OverridesFor<TDest>(typeMap, memberConverters, decided),
                skip,
                routed is null && !destType.IsValueType ? Mapper.GetInPlaceMapper(sourceType, destType, skip) : null)
            {
                Routed = routed,
                BuiltByCore = builtByCore,
                Constructed = constructed,
                Step = routed != null ? StepFor(sourceType, destType) : null,
            };

            // What the constructor, or an initialiser after it, gives one member, applied to what
            // construction actually populates, a member of a type the value can be assigned to.
            //
            // A member with a setter and no rule takes this mapper's value, and no later pass maps
            // it again. A member the pair ignores, gives a resolver, or puts a condition on takes
            // the core's convention value, which runs no hook of this mapper, and the conditional
            // and override passes then decide it as they did in 2.6.0. Deciding it here instead
            // passed null to a constructor that rejects null, and took the source's own instance
            // past a pair onto the same type when the condition held. A collection with no setter
            // that the constructor takes gets this mapper's collection, and is not filled again.
            Expression ConstructedMemberRule(
                string name, Expression source, Expression sourceValue, Expression mapped,
                out Func<Expression, Expression, Expression>? after)
            {
                after = null;
                PropertyInfo? member = null;
                foreach (var candidate in Mapper.GetCachedProperties(destType))
                {
                    if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase)) member = candidate;
                }

                if (member is null || !member.PropertyType.IsAssignableFrom(mapped.Type)) return mapped;

                if (!member.CanWrite)
                {
                    // The pass that would fill it cleared what the constructor put there and mapped
                    // every element again, and handed the source's own list, it cleared the source.
                    if (routes.Members is null || !routes.Members.ContainsKey(member.Name)) return mapped;
                    if (PropertyConversion.ElementTypeOf(member.PropertyType) is not { } item) return mapped;

                    // A constructor that did not keep the list it was given gets its elements
                    // copied in, as that pass would have filled it, without mapping them again.
                    handled.Add(member.Name);
                    var held = member;
                    after = (built, passed) => Expression.Call(
                        typeof(FluentMapper).GetMethod(nameof(Refill), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(item),
                        Expression.TypeAs(passed, typeof(IEnumerable<>).MakeGenericType(item)),
                        Expression.TypeAs(Expression.Property(built, held), typeof(ICollection<>).MakeGenericType(item)));

                    // An element that leads back to a source still under construction is null.
                    // See Construct.
                    if (!mapped.Type.IsAssignableFrom(sourceValue.Type) || SharedMemberHolder(sourceValue.Type, mapped.Type) is not { } holder) return mapped;

                    var map = NestedMapMethod(holder, mapped.Type);
                    return map.ReturnType == mapped.Type
                        ? Expression.Call(Expression.Constant(holder), map, Expression.Convert(sourceValue, typeof(object)))
                        : mapped;
                }

                if (typeMap?.IsIgnored(name) == true || typeMap?.GetCondition(name) != null
                    || ResolverFor(typeMap, memberConverters, name) != null)
                {
                    return PropertyConversion.TryBuild(sourceValue, sourceValue.Type, mapped.Type, Mapper.BuildNestedMapCall) ?? mapped;
                }

                if (routes.Hooked is null || !routes.Hooked.Contains(member.Name, StringComparer.OrdinalIgnoreCase)) return mapped;

                // The routed pass is left out for this member, so a constructor that took the value
                // and did not store it, or stored something else, gets it written to the member, as
                // that pass did in 2.6.0. An initialiser binds the member itself and needs no check.
                (populated ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(member.Name);
                var target = member;
                after = (built, passed) =>
                {
                    var property = Expression.Property(built, target);
                    var write = Expression.Assign(property, Expression.Convert(passed, target.PropertyType));
                    // A member with no getter cannot be compared, so it is written, as the routed
                    // pass did.
                    return target.PropertyType.IsValueType || passed.Type.IsValueType || !target.CanRead
                        ? write
                        : Expression.IfThen(Expression.Not(Expression.ReferenceEqual(property, passed)), write);
                };
                return mapped;
            }
        }

        /// <summary>
        /// Puts what a constructor was passed into the collection with no setter it left in place
        /// of it, as the pass that fills such a collection would.
        /// </summary>
        private static void Refill<T>(IEnumerable<T>? passed, ICollection<T>? held)
        {
            if (held is null || ReferenceEquals(passed, held) || held.IsReadOnly) return;

            held.Clear();
            if (passed is null) return;

            foreach (var item in passed) held.Add(item);
        }

        /// <summary>
        /// Adds the pass for each member that carries a condition and maps back through this
        /// mapper, and returns the members whose condition those passes have fully dealt with.
        /// </summary>
        /// <remarks>
        /// Elsewhere a condition picks between the value the convention pass produced and the
        /// default, so the convention pass maps the member first. For a member that is itself a
        /// configured pair that meant mapping it, running its BeforeMap and AfterMap, and throwing
        /// the result away when the condition was false, which mapping onto an existing
        /// destination never did. Here the condition is asked first and the member is mapped only
        /// when it holds.
        /// </remarks>
        private HashSet<string>? ConditionalPasses(
            Type sourceType, Type destType, ITypeMapConfiguration? typeMap,
            Dictionary<string, Func<object, object?>>? memberConverters, NestedRoutes routes,
            List<string> handled, List<Action<object, object>> passes)
        {
            if (typeMap is null) return null;

            HashSet<string>? decided = null;

            foreach (var destProp in Mapper.GetCachedProperties(destType))
            {
                var name = destProp.Name;
                if (!destProp.CanWrite || handled.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

                var condition = typeMap.GetCondition(name);
                if (condition is null) continue;

                Action<object, object>? single = null;
                if (routes.Members != null && routes.Members.TryGetValue(name, out var routed))
                {
                    single = routed;
                }
                else if (routes.Hooked != null && routes.Hooked.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    single = ConventionFor(sourceType, destType, EveryMemberBut(destType, name), routes);
                }

                if (single is null) continue;

                handled.Add(name);

                // The override pass writes the resolver's value or the default, so all that is
                // left to do here is keep the convention pass away from the member.
                if (ResolverFor(typeMap, memberConverters, name) != null) continue;

                var set = CompileSetter(destType, destProp);
                var unmapped = GetDefault(destProp.PropertyType);
                passes.Add((s, d) => { if (condition(s)) single(s, d); else set(d, unmapped); });
                (decided ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase)).Add(name);
            }

            return decided;
        }

        /// <summary>
        /// The members of one pair that have to map back through this mapper.
        /// </summary>
        private sealed class NestedRoutes
        {
            /// <summary>
            /// Members the convention pass maps with a nested call, which has to be this mapper's.
            /// </summary>
            internal readonly List<string>? Hooked;

            /// <summary>
            /// Members the convention pass hands over without a nested call, each with the pass
            /// that maps it here instead, keyed by destination member name.
            /// </summary>
            /// <remarks>
            /// Two shapes. A member whose source type is already the destination type is assigned by
            /// reference, and a collection with no setter is copied element by element by the core.
            /// Neither goes through the nested call the convention pass can be given.
            /// </remarks>
            internal readonly Dictionary<string, Action<object, object>>? Members;

            internal NestedRoutes(List<string>? hooked, Dictionary<string, Action<object, object>>? members)
            {
                Hooked = hooked;
                Members = members;
            }
        }

        // Which pairs exist is fixed once the configuration is built: AddTypeMap, AddReverseMap and
        // AddTypeConverter all throw on a sealed configuration, and a mapper cannot exist before
        // then. What a member routes to depends only on those pairs and on the two types, never on
        // what a pair says about its members, so these three caches do not carry a version. The
        // plans that use them do, and the call a routed member makes resolves a plan every time.
        private readonly ConcurrentDictionary<(Type, Type), NestedRoutes?> _routes = new();
        private readonly ConcurrentDictionary<Type, bool> _reachesConfiguration = new();
        private readonly ConcurrentDictionary<(Type, Type, string), Action<object, object>> _routedConventions = new();

        private NestedRoutes? RoutesFor(Type sourceType, Type destType) =>
            _routes.GetOrAdd((sourceType, destType), key => BuildRoutes(key.Item1, key.Item2));

        private NestedRoutes? BuildRoutes(Type sourceType, Type destType)
        {
            if (_config.GetAllTypeMaps().Count == 0 && !_config.HasTypeConverters) return null;

            List<string>? hooked = null;
            Dictionary<string, Action<object, object>>? members = null;
            Dictionary<string, IReadOnlyList<MemberInfo>>? bound = null;
            var sourceProps = Mapper.GetCachedReadableProperties(sourceType);

            foreach (var destProp in Mapper.GetCachedProperties(destType))
            {
                var memberType = destProp.PropertyType;

                if (destProp.CanWrite)
                {
                    if (!ReachesConfiguration(memberType)) continue;
                    if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp) || sourceProp is null) continue;

                    object? holder;

                    if (!memberType.IsAssignableFrom(sourceProp.PropertyType))
                    {
                        if (!PropertyConversion.IsComplexStruct(memberType))
                        {
                            (hooked ??= new List<string>()).Add(destProp.Name);
                            continue;
                        }

                        // The convention pass has no rule for a member that is a struct of another
                        // type and does not touch it, so there is no nested call to take over. A
                        // struct member is mapped here when a pair in the configuration applies to
                        // what the source member holds, and keeps what it has otherwise.
                        var kept = NewHolder(memberType, Unconfigured.ByConvention, sourceProp.PropertyType);
                        var mapOrKeep = kept.GetType().GetMethod(nameof(NestedMember<object>.MapOrKeep))!;
                        members ??= new Dictionary<string, Action<object, object>>(StringComparer.OrdinalIgnoreCase);
                        members[destProp.Name] = CompileMemberPass(sourceType, destType, (s, d) =>
                            Expression.Assign(
                                Expression.Property(d, destProp),
                                Expression.Call(
                                    Expression.Constant(kept),
                                    mapOrKeep,
                                    Expression.Convert(Expression.Property(s, sourceProp), typeof(object)),
                                    Expression.Property(d, destProp))));
                        continue;
                    }

                    holder = SharedMemberHolder(sourceProp.PropertyType, memberType);
                    if (holder is null) continue;

                    var map = NestedMapMethod(holder, memberType);
                    members ??= new Dictionary<string, Action<object, object>>(StringComparer.OrdinalIgnoreCase);
                    members[destProp.Name] = CompileMemberPass(sourceType, destType, (s, d) =>
                        Expression.Assign(
                            Expression.Property(d, destProp),
                            Expression.Call(
                                Expression.Constant(holder),
                                map,
                                Expression.Convert(Expression.Property(s, sourceProp), typeof(object)))));
                    continue;
                }

                // A collection with no setter. The core fills it with its own static mapper.
                if (PropertyConversion.ElementTypeOf(memberType) is not { } item || !ReachesConfiguration(item)) continue;

                bound ??= Mapper.GetBoundMembers(sourceType, destType);
                if (!bound.TryGetValue(destProp.Name, out var path) || path.Count != 1 || path[0] is not PropertyInfo filledFrom) continue;

                var filler = NewHolder(item, Unconfigured.Shared, PropertyConversion.ElementTypeOf(filledFrom.PropertyType));
                var fill = filler.GetType().GetMethod(nameof(NestedMember<object>.Fill))!;
                members ??= new Dictionary<string, Action<object, object>>(StringComparer.OrdinalIgnoreCase);
                members[destProp.Name] = CompileMemberPass(sourceType, destType, (s, d) =>
                    Expression.Call(
                        Expression.Constant(filler),
                        fill,
                        Expression.Convert(Expression.Property(s, filledFrom), typeof(System.Collections.IEnumerable)),
                        Expression.TypeAs(Expression.Property(d, destProp), typeof(ICollection<>).MakeGenericType(item))));
            }

            return hooked is null && members is null ? null : new NestedRoutes(hooked, members);
        }

        private static Action<object, object> CompileMemberPass(
            Type sourceType, Type destType, Func<Expression, Expression, Expression> body)
        {
            var source = Expression.Parameter(typeof(object), "s");
            var dest = Expression.Parameter(typeof(object), "d");

            var typedDest = destType.IsValueType
                ? Expression.Unbox(dest, destType)
                : (Expression)Expression.Convert(dest, destType);

            return Expression.Lambda<Action<object, object>>(
                body(Expression.Convert(source, sourceType), typedDest), source, dest).Compile();
        }

        /// <summary>
        /// The holder for a member the convention pass would assign by reference, or null when no
        /// pair in the configuration can apply to it and the reference is all there is to do.
        /// </summary>
        private object? SharedMemberHolder(Type sourceMember, Type destMember)
        {
            if (CollectionShape.Of(destMember) != null)
            {
                // A collection is rebuilt only when every element is certain to have a map.
                // Otherwise an element with none would come back as a copy made by convention,
                // where today it is the same instance.
                if (ElementsAlwaysHaveAMap(sourceMember, destMember))
                {
                    return NewHolder(destMember, Unconfigured.ByConvention, sourceMember);
                }

                // A pair for a derived type or an interface of the element can still apply to
                // what the collection holds. A List<User> holding an Admin was handed over whole,
                // so CreateMap<Admin, User>().ForMember(d => d.Password, o => o.Ignore()) never
                // ran and the Admin kept its password, where a member declared User was mapped.
                // The collection is rebuilt, each element that has a pair is mapped through it,
                // and every other element is the same instance it was.
                return ElementsMayHaveAMap(sourceMember, destMember)
                    ? NewHolder(destMember, Unconfigured.SharedElements, sourceMember)
                    : null;
            }

            foreach (var map in _config.GetAllTypeMaps())
            {
                if (!map.DestinationType.IsAssignableFrom(destMember)) continue;

                // The declared type is only what the member can hold, so a map for a derived type
                // or for an interface the value may implement counts, and the holder checks the
                // instance it is actually given.
                if (map.SourceType.IsAssignableFrom(sourceMember) || sourceMember.IsAssignableFrom(map.SourceType)
                    || map.SourceType.IsInterface || sourceMember.IsInterface)
                {
                    return NewHolder(destMember, Unconfigured.Shared, sourceMember);
                }
            }

            return null;
        }

        private bool ElementsAlwaysHaveAMap(Type sourceType, Type destType)
        {
            if (!TryElementTypes(sourceType, destType, out var sourceItem, out var destItem)) return false;

            if (CollectionShape.Of(destItem) != null)
            {
                return destItem.IsAssignableFrom(sourceItem) && ElementsAlwaysHaveAMap(sourceItem, destItem);
            }

            foreach (var map in _config.GetAllTypeMaps())
            {
                if (map.DestinationType.IsAssignableFrom(destItem) && map.SourceType.IsAssignableFrom(sourceItem)) return true;
            }

            return false;
        }

        /// <summary>
        /// Whether a pair in the configuration can apply to some element the collection may hold,
        /// counting pairs for a derived type or an interface of the declared element.
        /// </summary>
        /// <remarks>
        /// The same question <see cref="SharedMemberHolder"/> asks of a single member, asked of the
        /// element. An element that is itself a collection is left out.
        /// </remarks>
        private bool ElementsMayHaveAMap(Type sourceType, Type destType)
        {
            if (!TryElementTypes(sourceType, destType, out var sourceItem, out var destItem)) return false;

            // A dictionary's keys are mapped through their pair as its values are, so a pair for
            // the key type is reason enough to rebuild it.
            if (PairedKeyTypes(sourceType, destType) is { } keys && MayHaveAMap(keys.Source, keys.Dest)) return true;

            return CollectionShape.Of(destItem) == null && MayHaveAMap(sourceItem, destItem);
        }

        private bool MayHaveAMap(Type sourceItem, Type destItem)
        {
            foreach (var map in _config.GetAllTypeMaps())
            {
                if (!map.DestinationType.IsAssignableFrom(destItem)) continue;

                if (map.SourceType.IsAssignableFrom(sourceItem) || sourceItem.IsAssignableFrom(map.SourceType)
                    || map.SourceType.IsInterface || sourceItem.IsInterface)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The key types of a dictionary pair, or null when the pair is not two dictionaries.</summary>
        private static (Type Source, Type Dest)? PairedKeyTypes(Type sourceType, Type destType)
        {
            if (destType.IsArray || destType.GetGenericArguments().Length != 2) return null;

            var sourcePair = PropertyConversion.ElementTypeOf(sourceType);
            if (sourcePair is null || !sourcePair.IsGenericType || sourcePair.GetGenericTypeDefinition() != typeof(KeyValuePair<,>)) return null;

            return (sourcePair.GetGenericArguments()[0], destType.GetGenericArguments()[0]);
        }

        /// <summary>What each side of a collection pair holds, the value for a dictionary.</summary>
        private static bool TryElementTypes(Type sourceType, Type destType, out Type sourceItem, out Type destItem)
        {
            destItem = null!;
            sourceItem = PropertyConversion.ElementTypeOf(sourceType)!;
            if (sourceItem is null) return false;

            if (destType.IsArray)
            {
                destItem = destType.GetElementType()!;
                return true;
            }

            var arguments = destType.GetGenericArguments();
            destItem = arguments[arguments.Length - 1];

            // A dictionary is filled value by value, and enumerates as key and value pairs.
            if (arguments.Length == 2)
            {
                if (!sourceItem.IsGenericType || sourceItem.GetGenericTypeDefinition() != typeof(KeyValuePair<,>)) return false;
                sourceItem = sourceItem.GetGenericArguments()[1];
            }

            return true;
        }

        /// <summary>What a nested call does with an instance no pair in the configuration applies to.</summary>
        private enum Unconfigured
        {
            /// <summary>Maps it by convention, as the core's nested call would.</summary>
            ByConvention,

            /// <summary>Hands the instance over as it is, for a member the convention pass assigns by reference.</summary>
            Shared,

            /// <summary>
            /// For a collection the convention pass assigns by reference: a new collection, with
            /// each element a pair applies to mapped and every other element handed over as it is.
            /// </summary>
            SharedElements,
        }

        // named is what the source member, or the collection it fills from, is declared to hold.
        private object NewHolder(Type destType, Unconfigured unconfigured, Type? named) =>
            Activator.CreateInstance(typeof(NestedMember<>).MakeGenericType(destType), this, unconfigured, named)!;

        /// <summary>
        /// The convention pass for a pair, compiled with this mapper's nested call when a member
        /// needs it and taken from the core's cache when none does.
        /// </summary>
        private Action<object, object> ConventionFor(
            Type sourceType, Type destType, IReadOnlyCollection<string>? excluded, NestedRoutes? routes)
        {
            if (routes?.Hooked is null) return Mapper.GetInPlaceMapper(sourceType, destType, excluded);

            return _routedConventions.GetOrAdd(
                (sourceType, destType, ExclusionKey(excluded)),
                _ => Mapper.BuildInPlaceMapper(sourceType, destType, excluded, NestedCall, ElementFill.Static));
        }

        private static string ExclusionKey(IReadOnlyCollection<string>? excluded)
        {
            if (excluded is null || excluded.Count == 0) return string.Empty;

            var names = new List<string>(excluded.Count);
            foreach (var name in excluded) names.Add(name.ToLowerInvariant());
            names.Sort(StringComparer.Ordinal);
            return string.Join("\u001f", names);
        }

        /// <summary>
        /// The nested call the convention pass makes for one member: this mapper's when the
        /// destination can lead to a configured pair, and the core's own when it cannot.
        /// </summary>
        private Expression NestedCall(Expression value, Type targetType)
        {
            if (!ReachesConfiguration(targetType)) return Mapper.BuildNestedMapCall(value, targetType);

            var holder = NewHolder(targetType, Unconfigured.ByConvention, value.Type);

            return Expression.Call(
                Expression.Constant(holder),
                NestedMapMethod(holder, targetType),
                Expression.Convert(value, typeof(object)));
        }

        private static MethodInfo NestedMapMethod(object holder, Type destType) =>
            holder.GetType().GetMethod(CollectionShape.Of(destType) != null
                ? nameof(NestedMember<object>.MapCollection)
                : nameof(NestedMember<object>.Map))!;

        /// <summary>
        /// Whether mapping into this type can come to a pair the configuration has something to
        /// say about: the type itself, an element of it, or a member at any depth.
        /// </summary>
        /// <remarks>
        /// Asked of the destination type alone. The source side is only known as a declared type,
        /// and a member declared as a base type can hold an instance with members the base does
        /// not have, so an answer that read the source could say no where the instance says yes.
        /// A yes that turns out to be unneeded costs one plan lookup per call. A wrong no would
        /// put the member back on the core mapper, which is the defect.
        /// </remarks>
        private bool ReachesConfiguration(Type type)
        {
            if (_reachesConfiguration.TryGetValue(type, out var known)) return known;

            var seen = new HashSet<Type>();
            var pending = new Stack<Type>();
            pending.Push(type);

            while (pending.Count > 0)
            {
                var next = pending.Pop();
                if (!seen.Add(next)) continue;

                // The type is asked about as it is declared. A converter is registered for an exact
                // destination, and one to decimal? was missed while this looked at decimal instead,
                // so a converter that masks a nested value was skipped. A nullable's own type is
                // still reached below, as its generic argument.
                //
                // A generic type holding a larger instance of itself, G<T> with a G<List<T>>
                // member, never runs out of new types to visit, and each one costs the runtime a
                // type to load. Past a nesting no real graph has, the answer is yes, the one that
                // cannot leak.
                if (IsConfiguredDestination(next) || Nesting(next) > MaxNesting)
                {
                    _reachesConfiguration[type] = true;
                    return true;
                }

                if (next == typeof(object) || PropertyConversion.IsScalar(next) || next.IsPointer) continue;

                if (next.IsArray)
                {
                    pending.Push(next.GetElementType()!);
                    continue;
                }

                // Covers every collection, and a dictionary through the key and value of the pair
                // it enumerates as.
                if (next.IsGenericType)
                {
                    foreach (var argument in next.GetGenericArguments()) pending.Push(argument);
                }

                foreach (var contract in next.GetInterfaces())
                {
                    if (contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    {
                        pending.Push(contract.GetGenericArguments()[0]);
                    }
                }

                foreach (var member in Mapper.GetCachedProperties(next))
                {
                    if (member.CanWrite || PropertyConversion.ElementTypeOf(member.PropertyType) != null)
                    {
                        pending.Push(member.PropertyType);
                    }
                }
            }

            // Nothing the walk saw leads anywhere either, since each of them leads only to types
            // the walk also saw.
            foreach (var visited in seen) _reachesConfiguration[visited] = false;
            _reachesConfiguration[type] = false;
            return false;
        }

        private const int MaxNesting = 8;

        /// <summary>How many generic arguments or array elements deep a type is built.</summary>
        private static int Nesting(Type type)
        {
            if (type.IsArray) return 1 + Nesting(type.GetElementType()!);
            if (!type.IsGenericType) return 0;

            var deepest = 0;
            foreach (var argument in type.GetGenericArguments())
            {
                deepest = Math.Max(deepest, Nesting(argument));
            }

            return 1 + deepest;
        }

        private bool IsConfiguredDestination(Type type)
        {
            foreach (var map in _config.GetAllTypeMaps())
            {
                if (map.DestinationType.IsAssignableFrom(type)) return true;
            }

            return _config.HasTypeConverterTo(type);
        }

        /// <summary>
        /// Maps one nested member of one compiled pair through this mapper, remembering the plan
        /// it resolved last time.
        /// </summary>
        /// <remarks>
        /// The same shape as the core's own nested call, for the same reason: a given member of a
        /// given parent nearly always holds the same runtime type, so the plan is looked up when
        /// that type or the configuration version changes rather than on every call. The runtime
        /// type is still read every time, so a member declared as a base type maps as whatever it
        /// holds, which is what <c>Map&lt;TDest&gt;(object)</c> does at the top level.
        /// </remarks>
        private sealed class NestedMember<TDest>
        {
            private sealed class Resolved
            {
                internal readonly Type SourceType;
                internal readonly OverridePlan Plan;

                internal Resolved(Type sourceType, OverridePlan plan)
                {
                    SourceType = sourceType;
                    Plan = plan;
                }
            }

            private readonly FluentMapper _mapper;
            private readonly Unconfigured _unconfigured;
            private readonly Type? _named;

            // One reference, read and written whole. Two threads resolving at once compute the same
            // answer, so the loser overwriting the winner costs nothing.
            private volatile Resolved? _resolved;

            public NestedMember(FluentMapper mapper, Unconfigured unconfigured, Type? named)
            {
                _mapper = mapper;
                _unconfigured = unconfigured;
                _named = named;
            }

            private OverridePlan PlanFor(Type sourceType)
            {
                var resolved = _resolved;

                if (resolved is null
                    || !ReferenceEquals(resolved.SourceType, sourceType)
                    || resolved.Plan.Version != _mapper._config.Version)
                {
                    resolved = new Resolved(sourceType, _mapper.GetPlan<TDest>(sourceType, _named));
                    _resolved = resolved;
                }

                return resolved.Plan;
            }

            /// <summary>
            /// Maps a struct member when a pair applies to what the source member holds, and hands
            /// back what the destination already has when none does.
            /// </summary>
            public TDest? MapOrKeep(object? source, TDest? current)
            {
                if (source is null) return current;

                var sourceType = source.GetType();
                var plan = PlanFor(sourceType);

                return plan.Converter is null && plan.TypeMap is null
                    ? current
                    : _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            [System.Runtime.CompilerServices.MethodImpl(Mapper.OptimizedFromTheFirstCall)]
            public TDest? Map(object? source)
            {
                if (source is null) return default;

                var sourceType = source.GetType();
                var plan = PlanFor(sourceType);

                if (_unconfigured == Unconfigured.Shared && plan.Converter is null && plan.TypeMap is null)
                {
                    return (TDest)source;
                }

                if (Mapper.EndsStretch() && plan.Routed != null && !typeof(TDest).IsValueType)
                {
                    return _mapper.MapRoutedStretch<TDest>(source, plan);
                }

                // Straight to where the entry point would end up for such a plan. Each level of a
                // nested chain is this call again, and the two frames in between came out of how
                // deep a chain maps before the stack guard stops it.
                return plan.Routed != null && !typeof(TDest).IsValueType
                    ? _mapper.MapRouted<TDest>(source, plan)
                    : _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            /// <summary>
            /// Maps an instance of another type than the member declares through the pair or the
            /// converter the configuration has for that type, and hands it to the converter
            /// registered for the declared type when it has neither.
            /// </summary>
            public object? MapOrConvert(object source, Func<object, object> declaredConverter)
            {
                var sourceType = source.GetType();
                var plan = PlanFor(sourceType);

                if (plan.Converter is null && plan.TypeMap is null) return declaredConverter(source);

                return LeavesItsLevelUncounted(plan)
                    ? _mapper.MapCounted<TDest>(source, sourceType, plan)
                    : _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            /// <summary>
            /// <see cref="Map"/> for a member that is a collection, which can hold a collection of
            /// another type than it declares: an <c>Owner[]</c> in a <c>Member[]</c>, or a
            /// <c>List&lt;Owner&gt;</c> in an <c>IEnumerable&lt;Member&gt;</c>.
            /// </summary>
            // A method of its own, so that Map, one frame of every level of a nested chain, holds
            // nothing for a case only a collection has.
            public TDest? MapCollection(object? source)
            {
                if (source is null) return default;

                var sourceType = source.GetType();
                if (_unconfigured == Unconfigured.SharedElements) return MapElements(source, sourceType);
                if (!ReferenceEquals(sourceType, _named)) return MapHeldAs(source, sourceType);

                var plan = PlanFor(sourceType);

                return _unconfigured == Unconfigured.Shared && plan.Converter is null && plan.TypeMap is null
                    ? (TDest)source
                    : _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            /// <summary>
            /// Rebuilds a collection the convention pass would hand over whole, mapping each
            /// element a pair applies to and keeping every other element as it is.
            /// </summary>
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private TDest? MapElements(object source, Type sourceType)
            {
                var plan = PlanFor(sourceType);
                var unpaired = plan.Converter is null && plan.TypeMap is null;

                // Rebuilt only when the result is the same kind of collection as the source: a
                // List, an array, a HashSet or a Dictionary, the last two with the source's
                // comparer. Anything else, a SortedDictionary or a Queue behind an interface
                // member for instance, is handed over whole as before, rather than come back as
                // another type.
                if (unpaired
                    && source is System.Collections.IEnumerable sequence
                    && CollectionShapeFor<TDest>.Shape is { } shape
                    && ReferenceEquals(sourceType, shape.Builds)
                    && shape.Map(_mapper, sequence, _named, keepUnpaired: true) is { } filled)
                {
                    return (TDest)filled;
                }

                return unpaired ? (TDest)source : _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            /// <summary>
            /// Maps a collection held as another type than its own, so that what the member
            /// declares can settle a tie between the pairs for an element.
            /// </summary>
            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            private TDest? MapHeldAs(object source, Type sourceType)
            {
                var plan = PlanFor(sourceType);

                if (_unconfigured == Unconfigured.Shared && plan.Converter is null && plan.TypeMap is null)
                {
                    return (TDest)source;
                }

                if (plan.Converter is null
                    && source is System.Collections.IEnumerable sequence
                    && source is not string
                    && CollectionShapeFor<TDest>.Shape!.Map(_mapper, sequence, _named) is { } filled)
                {
                    return (TDest)filled;
                }

                return _mapper.MapInternal<TDest>(source, sourceType, plan);
            }

            /// <summary>
            /// Fills a collection that has no setter, the way the core does, with each element
            /// mapped through this mapper.
            /// </summary>
            public void Fill(System.Collections.IEnumerable? source, ICollection<TDest>? destination)
            {
                if (destination is null || destination.IsReadOnly) return;

                destination.Clear();
                if (source is null) return;

                Type? resolvedFor = null;
                OverridePlan? plan = null;

                // An element is counted when nothing built was counted for it, settled once its map
                // has returned: the previous one here, the last one after the loop.
                var settle = false;
                var mark = 0;
                foreach (var item in source)
                {
                    if (settle) Mapper.ChargeUnbuilt(mark);
                    settle = true;
                    mark = Mapper.ChargeMark;
                    if (item is null)
                    {
                        destination.Add(default!);
                        continue;
                    }

                    var itemType = item.GetType();

                    if (!ReferenceEquals(itemType, resolvedFor))
                    {
                        resolvedFor = itemType;
                        plan = _mapper.GetPlan<TDest>(itemType, _named);
                    }

                    destination.Add(item is TDest same && plan!.Converter is null && plan.TypeMap is null
                        ? same
                        : _mapper.MapInternal<TDest>(item, itemType, plan)!);
                }

                if (settle) Mapper.ChargeUnbuilt(mark);
            }
        }

        private static bool HasPairOntoItsOwnKind(MapperConfiguration config)
        {
            foreach (var map in config.GetAllTypeMaps())
            {
                var from = map.SourceType;
                var to = map.DestinationType;

                // An instance can only be mapped onto its own kind by a pair whose two types can
                // both describe it: one derives from the other, or one is an interface.
                if (to.IsAssignableFrom(from) || from.IsAssignableFrom(to) || from.IsInterface || to.IsInterface) return true;
            }

            return false;
        }

        private bool CopiesOnceFor(ITypeMapConfiguration? typeMap, Type sourceType, Type destType) =>
            _copiesOnce && typeMap != null && !sourceType.IsValueType && destType.IsAssignableFrom(sourceType);

        [ThreadStatic]
        private static CopyScope? _copyScope;

        /// <summary>
        /// The copies the call in progress on this thread has made of instances mapped onto their
        /// own kind.
        /// </summary>
        /// <remarks>
        /// A pair from a type to itself copies a member the convention pass used to hand over by
        /// reference, and graphs of one type point back at themselves: a child holds its parent.
        /// Mapped one reference at a time, a root with three children was copied again under each
        /// child, and again under each child of each of those copies, until the depth ceiling
        /// stopped it sixteen rounds later. That is 3 to the 16th copies, and it did not return.
        ///
        /// So within one call an instance is copied once, and every other reference to it receives
        /// that copy. The destination graph keeps the shape of the source graph, a reference back
        /// to an instance still being mapped included, and the work is one copy per instance.
        ///
        /// Kept per thread like the core's depth count. The mapper is part of the key because a
        /// hook can call a second mapper, with other rules, on an instance the first is mapping.
        /// For a pair the named type picked from several that fit, a token for that pair stands
        /// in for the mapper, because the same instance under another declaration goes through
        /// another pair.
        /// </remarks>
        private sealed class CopyScope
        {
            // The first copy of a call is kept here and the rest in the dictionary, so a call that
            // makes one copy, Map<User, User>(user) being the usual one, allocates nothing for it.
            private Key _first;
            private object? _firstCopy;
            private int _firstOrder;
            private Dictionary<Key, Entry>? _copies;

            // The sources whose constructor arguments are being mapped, which have no copy yet.
            private HashSet<Key>? _constructing;

            // Counts the copies this call has recorded, so each one knows which came after it.
            private int _order;

            /// <summary>How many calls deep this thread is. The copies last until it is back at zero.</summary>
            internal int Depth;

            // The plan is handed over whole and read here. MapRouted is one frame of every level
            // of a nested chain, and reading the field there cost that frame two more slots.
            internal bool TryGet(OverridePlan plan, object source, Type destType, out object copy) =>
                TryGet(plan.CopiedFor, source, destType, out copy);

            internal void Add(OverridePlan plan, object source, Type destType, object copy) =>
                Add(plan.CopiedFor, source, destType, copy);

            internal void Undo(OverridePlan plan, object source, Type destType, object? copy) =>
                Undo(plan.CopiedFor, source, destType, copy, null, 0);

            internal bool TryGet(object owner, object source, Type destType, out object copy) =>
                TryGet(owner, source, destType, out copy, out _);

            /// <param name="owner">What the copy was recorded for.</param>
            /// <param name="source">The source instance.</param>
            /// <param name="destType">The destination type it was recorded as.</param>
            /// <param name="copy">The copy, when there is one.</param>
            /// <param name="order">Where the copy stands among the copies of the call.</param>
            internal bool TryGet(object owner, object source, Type destType, out object copy, out int order)
            {
                var key = new Key(owner, source, destType);

                if (_firstCopy != null && KeyComparer.Instance.Equals(_first, key))
                {
                    copy = _firstCopy;
                    order = _firstOrder;
                    return true;
                }

                if (_copies != null && _copies.TryGetValue(key, out var entry))
                {
                    copy = entry.Copy;
                    order = entry.Order;
                    return true;
                }

                copy = null!;
                order = 0;
                return false;
            }

            internal void Add(object owner, object source, Type destType, object copy) =>
                Put(new Key(owner, source, destType), copy, ++_order);

            private void Put(Key key, object copy, int order)
            {
                if (_firstCopy is null || KeyComparer.Instance.Equals(_first, key))
                {
                    _first = key;
                    _firstCopy = copy;
                    _firstOrder = order;
                }
                else
                {
                    (_copies ??= new Dictionary<Key, Entry>(KeyComparer.Instance))[key] = new Entry(copy, order);
                }
            }

            /// <summary>
            /// Takes back a copy whose map left by exception, and every copy recorded after it.
            /// </summary>
            /// <remarks>
            /// A copy is recorded before its members are mapped. A hook that caught the failure of
            /// an inner Map left that half-built copy here, and the outer call then handed it out
            /// for the same source without mapping it. The copies made under it go with it,
            /// because a finished child still points at the half-built parent.
            /// </remarks>
            /// <param name="owner">What the copy was recorded for: the mapper, or the token of a named pair.</param>
            /// <param name="source">The source instance.</param>
            /// <param name="destType">The destination type it was recorded as.</param>
            /// <param name="copy">The copy the failed map recorded, or null when it had not built one.</param>
            /// <param name="replaced">The copy it took the place of, which is the copy again.</param>
            /// <param name="replacedOrder">
            /// Where that copy stood among the copies of the call, which is where it stands again.
            /// Put back as the newest copy, it was taken for one made under whichever older map
            /// failed next, and removed with that map's copies.
            /// </param>
            internal void Undo(object owner, object source, Type destType, object? copy, object? replaced, int replacedOrder)
            {
                if (copy is null) return;

                var key = new Key(owner, source, destType);
                int from;

                if (_firstCopy != null && KeyComparer.Instance.Equals(_first, key) && ReferenceEquals(_firstCopy, copy))
                {
                    from = _firstOrder;
                }
                else if (_copies != null && _copies.TryGetValue(key, out var own) && ReferenceEquals(own.Copy, copy))
                {
                    from = own.Order;
                }
                else
                {
                    return;
                }

                RemoveFrom(from);

                if (replaced != null) Put(key, replaced, replacedOrder);
            }

            /// <summary>How many copies this call has recorded so far.</summary>
            internal int Recorded => _order;

            /// <summary>Takes back every copy recorded after the first <paramref name="mark"/>.</summary>
            internal void TakeBackAfter(int mark) => RemoveFrom(mark + 1);

            private void RemoveFrom(int from)
            {
                if (_firstCopy != null && _firstOrder >= from)
                {
                    _first = default;
                    _firstCopy = null;
                }

                if (_copies != null)
                {
                    List<Key>? later = null;
                    foreach (var entry in _copies)
                    {
                        if (entry.Value.Order >= from) (later ??= new List<Key>()).Add(entry.Key);
                    }

                    if (later != null)
                    {
                        foreach (var stale in later) _copies.Remove(stale);
                    }
                }
            }

            internal bool IsConstructing(OverridePlan plan, object source, Type destType) =>
                _constructing?.Contains(new Key(plan.CopiedFor, source, destType)) == true;

            internal void StartConstructing(OverridePlan plan, object source, Type destType) =>
                (_constructing ??= new HashSet<Key>(KeyComparer.Instance)).Add(new Key(plan.CopiedFor, source, destType));

            internal void EndConstructing(OverridePlan plan, object source, Type destType) =>
                _constructing?.Remove(new Key(plan.CopiedFor, source, destType));

            internal void Leave()
            {
                if (--Depth != 0) return;

                // Kept for the next call on this thread, emptied so it holds no source.
                _constructing?.Clear();

                _first = default;
                _firstCopy = null;
                _copies = null;
                _order = 0;
            }

            private readonly struct Entry
            {
                internal readonly object Copy;
                internal readonly int Order;

                internal Entry(object copy, int order)
                {
                    Copy = copy;
                    Order = order;
                }
            }

            private readonly struct Key
            {
                internal readonly object Owner;
                internal readonly object Source;
                internal readonly Type DestType;

                internal Key(object owner, object source, Type destType)
                {
                    Owner = owner;
                    Source = source;
                    DestType = destType;
                }
            }

            // By instance. A record, or anything else that overrides Equals, would make two
            // distinct sources look like one.
            private sealed class KeyComparer : IEqualityComparer<Key>
            {
                internal static readonly KeyComparer Instance = new();

                public bool Equals(Key x, Key y) =>
                    ReferenceEquals(x.Source, y.Source) && ReferenceEquals(x.DestType, y.DestType) && ReferenceEquals(x.Owner, y.Owner);

                public int GetHashCode(Key key) =>
                    System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Source) ^ key.DestType.GetHashCode();
            }
        }

        #endregion

        private static object? GetDefault(Type type)
        {
            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }

        #region Which pair applies

        /// <summary>The pair chosen for an instance, or the pairs it could not choose between.</summary>
        private readonly struct PairChoice
        {
            internal readonly ITypeMapConfiguration? Pair;
            internal readonly ITypeMapConfiguration[]? Tied;

            internal PairChoice(ITypeMapConfiguration? pair, ITypeMapConfiguration[]? tied)
            {
                Pair = pair;
                Tied = tied;
            }
        }

        private sealed class Candidate
        {
            internal readonly ITypeMapConfiguration Map;
            internal readonly int Distance;

            /// <summary>Reached through <c>Include</c>, so it builds its own destination type.</summary>
            internal readonly bool Included;

            internal Candidate(ITypeMapConfiguration map, int distance, bool included)
            {
                Map = map;
                Distance = distance;
                Included = included;
            }
        }

        /// <summary>
        /// The pair that applies to an instance of one type mapped to one destination type.
        /// </summary>
        /// <remarks>
        /// This used to return the first registered pair whose source the instance could be cast
        /// to. With <c>CreateMap&lt;Person, View&gt;()</c> registered before
        /// <c>CreateMap&lt;User, View&gt;()</c>, an Admin was mapped through the Person pair and
        /// the Ignore on the User pair was skipped, and swapping the two lines changed the result.
        ///
        /// The order pairs were registered in is not looked at. The pair for the instance's own
        /// type wins. After that the nearest wins: a base class counts its steps up from the
        /// instance, and an interface counts the steps up to the class that brought it in. Of two
        /// interfaces at one level the one that extends the other wins. Of pairs with one source
        /// type, the one whose destination is nearest the type asked for wins, and a pair reached
        /// through Include comes after those. Whatever is still level is returned as a tie for
        /// the caller to settle by the type it named, or to refuse.
        /// </remarks>
        /// <param name="instanceType">The type of the instance being mapped.</param>
        /// <param name="destType">The destination type asked for, or the type of the destination handed in.</param>
        /// <param name="ontoExisting">
        /// The destination already exists, so a pair registered with <c>Include</c> applies only
        /// as the pair for that instance's type, never by building another.
        /// </param>
        private PairChoice ChoosePair(Type instanceType, Type destType, bool ontoExisting)
        {
            var exact = _config.GetTypeMap(instanceType, destType);
            if (exact != null) return new PairChoice(exact, null);

            List<Candidate>? candidates = null;

            foreach (var map in _config.GetAllTypeMaps())
            {
                if (!map.SourceType.IsAssignableFrom(instanceType) || !map.DestinationType.IsAssignableFrom(destType)) continue;

                Consider(ref candidates, map, instanceType, included: false);
                if (ontoExisting) continue;

                foreach (var (derivedSource, derivedDest) in map.GetDerivedMappings())
                {
                    if (derivedDest == destType || !derivedSource.IsAssignableFrom(instanceType) || !destType.IsAssignableFrom(derivedDest)) continue;

                    if (_config.GetTypeMap(derivedSource, derivedDest) is { } derived)
                    {
                        Consider(ref candidates, derived, instanceType, included: true);
                    }
                }
            }

            if (candidates is null) return default;

            var nearest = int.MaxValue;
            foreach (var candidate in candidates) nearest = Math.Min(nearest, candidate.Distance);
            candidates.RemoveAll(candidate => candidate.Distance != nearest);

            // An interface that another candidate's interface extends is the less derived of the two.
            candidates.RemoveAll(candidate => candidate.Map.SourceType.IsInterface && candidates.Exists(other =>
                other.Map.SourceType.IsInterface
                && other.Map.SourceType != candidate.Map.SourceType
                && candidate.Map.SourceType.IsAssignableFrom(other.Map.SourceType)));

            var chosen = new List<ITypeMapConfiguration>();
            foreach (var candidate in candidates)
            {
                if (IsBestForItsSource(candidate, candidates)) chosen.Add(candidate.Map);
            }

            return chosen.Count == 1 ? new PairChoice(chosen[0], null) : new PairChoice(null, chosen.ToArray());
        }

        private static void Consider(ref List<Candidate>? candidates, ITypeMapConfiguration map, Type instanceType, bool included)
        {
            candidates ??= new List<Candidate>();

            // A pair is never both a fit for the type asked for and included below it, so one
            // reached twice was reached the same way.
            foreach (var known in candidates)
            {
                if (ReferenceEquals(known.Map, map)) return;
            }

            candidates.Add(new Candidate(map, Distance(map.SourceType, instanceType), included));
        }

        /// <summary>How far a pair's source type is from the instance's type. The instance's own type is nearest of all.</summary>
        private static int Distance(Type source, Type instanceType)
        {
            if (source == instanceType) return -1;

            var steps = 0;

            if (!source.IsInterface)
            {
                for (var type = instanceType; type != null && type != source; type = type.BaseType) steps++;
                return steps;
            }

            // An interface is as near as the class that brought it in: the furthest class up that
            // still implements it.
            var at = 0;
            for (var type = instanceType; type != null && source.IsAssignableFrom(type); type = type.BaseType) at = steps++;
            return at;
        }

        /// <summary>
        /// Whether no other candidate with the same source type has a destination that fits better.
        /// </summary>
        private static bool IsBestForItsSource(Candidate candidate, List<Candidate> candidates)
        {
            foreach (var other in candidates)
            {
                if (ReferenceEquals(other, candidate) || other.Map.SourceType != candidate.Map.SourceType) continue;

                // A pair for the type asked for, or a base of it, comes before one that would build
                // a type of its own.
                if (candidate.Included != other.Included)
                {
                    if (candidate.Included) return false;
                    continue;
                }

                // Of two that fit the type asked for, the more derived destination is the nearer.
                if (!candidate.Included
                    && other.Map.DestinationType != candidate.Map.DestinationType
                    && candidate.Map.DestinationType.IsAssignableFrom(other.Map.DestinationType))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Settles a tie by the type the caller named, and refuses when that does not settle it.
        /// </summary>
        private static ITypeMapConfiguration PairNamed(ITypeMapConfiguration[] tied, Type? named, Type instanceType, Type destType)
        {
            ITypeMapConfiguration? pair = null;
            var several = false;

            if (named != null) named = Nullable.GetUnderlyingType(named) ?? named;

            foreach (var candidate in tied)
            {
                if (candidate.SourceType != named) continue;

                several = pair != null;
                pair = candidate;
            }

            if (pair != null && !several) return pair;

            var pairs = new List<string>();
            foreach (var candidate in tied)
            {
                pairs.Add($"CreateMap<{candidate.SourceType.Name}, {candidate.DestinationType.Name}>");
            }

            throw new InvalidOperationException(
                $"More than one pair fits a {instanceType.Name} mapped to {destType.Name} and none is nearer than the others: "
                + string.Join(", ", pairs)
                + ". Name the source type of the pair to use as TSource in Map<TSource, TDest>, declare the member or the collection as that type, "
                + $"or add CreateMap<{instanceType.Name}, {destType.Name}>. "
                + "This is found when the pair is first mapped, not when the configuration is built.");
        }

        #endregion
    }

    #endregion

}
