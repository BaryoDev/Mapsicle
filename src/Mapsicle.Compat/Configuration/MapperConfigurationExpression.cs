using AutoMapper.Features;
using AutoMapper.Internal.Mappers;
using AutoMapper.Mappers;
using AutoMapper.QueryableExtensions.Impl;

namespace AutoMapper;

/// <summary>Collects the profiles, maps and settings a <see cref="MapperConfiguration"/> is built from.</summary>
public sealed class MapperConfigurationExpression : Profile, IGlobalConfigurationExpression
{
    private readonly List<Profile> _profiles = [];
    private readonly List<Action<ValidationContext>> _validators = [];
    private Func<Type, object> _serviceCtor = Activator.CreateInstance;
    private List<IProjectionMapper> _projectionMappers;

    public MapperConfigurationExpression() { }

    public List<IObjectMapper> Mappers { get; } = MapperRegistry.Mappers();
    public Features<IGlobalFeature> Features { get; } = new();
    public IGlobalConfigurationExpression Advanced => this;

    /// <inheritdoc cref="IGlobalConfigurationExpression.AllowAdditiveTypeMapCreation"/>
    public bool AllowAdditiveTypeMapCreation { get; set; }

    Func<Type, object> IGlobalConfigurationExpression.ServiceCtor => _serviceCtor;
    IReadOnlyCollection<IProfileConfiguration> IGlobalConfigurationExpression.Profiles => _profiles;
    int IGlobalConfigurationExpression.MaxExecutionPlanDepth { get; set; } = 1;
    int IGlobalConfigurationExpression.RecursiveQueriesMaxDepth { get; set; }
    List<Action<ValidationContext>> IGlobalConfigurationExpression.Validators => _validators;
    List<IProjectionMapper> IGlobalConfigurationExpression.ProjectionMappers => _projectionMappers ??= ProjectionBuilder.DefaultProjectionMappers();

    void IGlobalConfigurationExpression.Validator(Action<ValidationContext> validator) =>
        _validators.Add(validator ?? throw new ArgumentNullException(nameof(validator)));

    public void ConstructServicesUsing(Func<Type, object> constructor) => _serviceCtor = constructor ?? throw new ArgumentNullException(nameof(constructor));

    public void CreateProfile(string profileName, Action<IProfileExpression> config) => AddProfile(new Profile(profileName, config));
    public void AddProfile(Profile profile) => _profiles.Add(profile);
    public void AddProfile<TProfile>() where TProfile : Profile, new() => AddProfile(new TProfile());
    public void AddProfile(Type profileType) => AddProfile((Profile)Activator.CreateInstance(profileType));

    public void AddProfiles(IEnumerable<Profile> enumerableOfProfiles)
    {
        foreach (var profile in enumerableOfProfiles)
        {
            AddProfile(profile);
        }
    }

    public void AddMaps(IEnumerable<Assembly> assembliesToScan) => Scan(assembliesToScan);
    public void AddMaps(params Assembly[] assembliesToScan) => Scan(assembliesToScan);
    public void AddMaps(IEnumerable<string> assemblyNamesToScan) => Scan(assemblyNamesToScan.Select(Assembly.Load));
    public void AddMaps(params string[] assemblyNamesToScan) => Scan(assemblyNamesToScan.Select(Assembly.Load));
    public void AddMaps(IEnumerable<Type> typesFromAssembliesContainingMappingDefinitions) => Scan(typesFromAssembliesContainingMappingDefinitions.Select(type => type.Assembly));
    public void AddMaps(params Type[] typesFromAssembliesContainingMappingDefinitions) => Scan(typesFromAssembliesContainingMappingDefinitions.Select(type => type.Assembly));

    private void Scan(IEnumerable<Assembly> assemblies)
    {
        var fromAttributes = new Profile(nameof(AutoMapAttribute));
        foreach (var type in assemblies.Where(assembly => !assembly.IsDynamic && assembly != typeof(Profile).Assembly).SelectMany(assembly => assembly.GetTypes()))
        {
            if (typeof(Profile).IsAssignableFrom(type) && !type.IsAbstract && !type.ContainsGenericParameters)
            {
                AddProfile(type);
            }
            foreach (var attribute in type.GetCustomAttributes<AutoMapAttribute>())
            {
                AddFromAttribute(fromAttributes, type, attribute);
            }
        }
        AddProfile(fromAttributes);
    }

    private static void AddFromAttribute(Profile profile, Type destinationType, AutoMapAttribute attribute)
    {
        var map = (MappingExpression)profile.CreateMap(attribute.SourceType, destinationType);
        foreach (var member in destinationType.GetMembers(BindingFlags.Public | BindingFlags.Instance))
        {
            foreach (var provider in member.GetCustomAttributes().OfType<IMemberConfigurationProvider>())
            {
                map.ForMember(member, provider.ApplyConfiguration);
            }
        }
        attribute.ApplyConfiguration(map);
    }
}
