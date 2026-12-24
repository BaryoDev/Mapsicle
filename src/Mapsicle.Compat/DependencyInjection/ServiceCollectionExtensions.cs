using AutoMapper;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the mapper, its configuration, and the resolvers and converters found in the scanned assemblies.</summary>
public static class ServiceCollectionExtensions
{
    private static readonly Type[] ServiceInterfaces =
        [typeof(AutoMapper.IValueResolver<,,>), typeof(IMemberValueResolver<,,,>), typeof(ITypeConverter<,>), typeof(IValueConverter<,>), typeof(IMappingAction<,>)];

    /// <summary>Configures the mapper in place, scanning nothing.</summary>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IMapperConfigurationExpression> configAction) =>
        Add(services, WithoutServices(configAction), null);

    /// <summary>Adds the profiles found in the assemblies.</summary>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, params Assembly[] assemblies) =>
        Add(services, null, assemblies);

    /// <summary>Configures the mapper and adds the profiles found in the assemblies.</summary>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IMapperConfigurationExpression> configAction, params Assembly[] assemblies) =>
        Add(services, WithoutServices(configAction), assemblies);

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Assembly[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IServiceProvider, IMapperConfigurationExpression> configAction, params Assembly[] assemblies) =>
        Add(services, configAction, assemblies);

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Assembly[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IMapperConfigurationExpression> configAction,
        IEnumerable<Assembly> assemblies, ServiceLifetime serviceLifetime = ServiceLifetime.Transient) =>
        Add(services, WithoutServices(configAction), assemblies, serviceLifetime);

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Assembly[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IServiceProvider, IMapperConfigurationExpression> configAction,
        IEnumerable<Assembly> assemblies, ServiceLifetime serviceLifetime = ServiceLifetime.Transient) =>
        Add(services, configAction, assemblies, serviceLifetime);

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Assembly[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, IEnumerable<Assembly> assemblies, ServiceLifetime serviceLifetime = ServiceLifetime.Transient) =>
        Add(services, null, assemblies, serviceLifetime);

    /// <summary>Adds the profiles found in the assemblies of these types.</summary>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, params Type[] profileAssemblyMarkerTypes) =>
        Add(services, null, AssembliesOf(profileAssemblyMarkerTypes));

    /// <summary>Configures the mapper and adds the profiles found in the assemblies of these types.</summary>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IMapperConfigurationExpression> configAction, params Type[] profileAssemblyMarkerTypes) =>
        Add(services, WithoutServices(configAction), AssembliesOf(profileAssemblyMarkerTypes));

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Type[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IServiceProvider, IMapperConfigurationExpression> configAction, params Type[] profileAssemblyMarkerTypes) =>
        Add(services, configAction, AssembliesOf(profileAssemblyMarkerTypes));

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Type[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IMapperConfigurationExpression> configAction,
        IEnumerable<Type> profileAssemblyMarkerTypes, ServiceLifetime serviceLifetime = ServiceLifetime.Transient) =>
        Add(services, WithoutServices(configAction), AssembliesOf(profileAssemblyMarkerTypes), serviceLifetime);

    /// <inheritdoc cref="AddAutoMapper(IServiceCollection, Action{IMapperConfigurationExpression}, Type[])"/>
    public static IServiceCollection AddAutoMapper(this IServiceCollection services, Action<IServiceProvider, IMapperConfigurationExpression> configAction,
        IEnumerable<Type> profileAssemblyMarkerTypes, ServiceLifetime serviceLifetime = ServiceLifetime.Transient) =>
        Add(services, configAction, AssembliesOf(profileAssemblyMarkerTypes), serviceLifetime);

    private static IEnumerable<Assembly> AssembliesOf(IEnumerable<Type> types) => types.Select(type => type.Assembly);

    private static Action<IServiceProvider, IMapperConfigurationExpression> WithoutServices(Action<IMapperConfigurationExpression> configAction) =>
        (_, configuration) => configAction?.Invoke(configuration);

    private static IServiceCollection Add(IServiceCollection services, Action<IServiceProvider, IMapperConfigurationExpression> configAction,
        IEnumerable<Assembly> assemblies, ServiceLifetime serviceLifetime = ServiceLifetime.Transient)
    {
        services.AddOptions();
        if (configAction != null)
        {
            services.AddTransient<IConfigureOptions<MapperConfigurationExpression>>(provider =>
                new ConfigureNamedOptions<MapperConfigurationExpression>(Options.Options.DefaultName, options => configAction(provider, options)));
        }
        if (assemblies != null)
        {
            Scan(services, [.. assemblies.Where(assembly => !assembly.IsDynamic && assembly != typeof(Mapper).Assembly).Distinct()]);
        }
        // A second call adds to the configuration. The mapper itself is registered once.
        if (services.Any(service => service.ServiceType == typeof(IMapper)))
        {
            return services;
        }
        services.AddSingleton<AutoMapper.IConfigurationProvider>(provider =>
            new MapperConfiguration(provider.GetRequiredService<IOptions<MapperConfigurationExpression>>().Value));
        services.Add(new(typeof(IMapper), provider => new Mapper(provider.GetRequiredService<AutoMapper.IConfigurationProvider>(), provider.GetService), serviceLifetime));
        return services;
    }

    private static void Scan(IServiceCollection services, Assembly[] assemblies)
    {
        services.Configure<MapperConfigurationExpression>(options => options.AddMaps(assemblies));
        foreach (var type in assemblies.SelectMany(assembly => assembly.GetTypes()).Where(IsService))
        {
            services.TryAddTransient(type);
        }
    }

    private static bool IsService(Type type) => type.IsClass && !type.IsAbstract && Array.Exists(ServiceInterfaces, definition => type.GetGenericInterface(definition) != null);
}
