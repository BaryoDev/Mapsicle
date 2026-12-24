namespace AutoMapper.Features;

/// <summary>An extension set on the configuration, run before the maps are built.</summary>
public interface IGlobalFeature
{
    void Configure(IGlobalConfiguration configuration);
}

/// <summary>An extension set on one map.</summary>
public interface IMappingFeature
{
    void Configure(TypeMap typeMap);

    /// <summary>The feature for the reverse map, or null for none.</summary>
    IMappingFeature Reverse();
}

/// <summary>An extension stored in the finished configuration.</summary>
public interface IRuntimeFeature
{
    void Seal(IGlobalConfiguration configuration);
}

/// <summary>At most one feature of each type, in the order they were first set.</summary>
public class Features<TFeature>
{
    private readonly List<TFeature> _features = [];

    public int Count => _features.Count;

    public TFeatureToFind Get<TFeatureToFind>() where TFeatureToFind : TFeature =>
        IndexOf(typeof(TFeatureToFind)) is >= 0 and var index ? (TFeatureToFind)_features[index] : default;

    /// <summary>Adds the feature, replacing one of the same type.</summary>
    public void Set(TFeature feature)
    {
        var index = IndexOf(feature.GetType());
        if (index < 0)
        {
            _features.Add(feature);
        }
        else
        {
            _features[index] = feature;
        }
    }

    public List<TFeature>.Enumerator GetEnumerator() => _features.GetEnumerator();

    private int IndexOf(Type type) => _features.FindIndex(feature => feature.GetType() == type);
}

public static class FeatureExtensions
{
    /// <summary>Sets a feature for the whole configuration.</summary>
    public static IMapperConfigurationExpression SetFeature(this IMapperConfigurationExpression configuration, IGlobalFeature feature)
    {
        configuration.Internal().Features.Set(feature);
        return configuration;
    }

    /// <summary>Sets a feature for one map.</summary>
    public static IMappingExpression<TSource, TDestination> SetFeature<TSource, TDestination>(this IMappingExpression<TSource, TDestination> mapping, IMappingFeature feature)
    {
        mapping.Features.Set(feature);
        return mapping;
    }

    internal static void Seal(this Features<IRuntimeFeature> features, IGlobalConfiguration configuration)
    {
        foreach (var feature in features)
        {
            feature.Seal(configuration);
        }
    }

    public static void ReverseTo(this Features<IMappingFeature> features, Features<IMappingFeature> reversedFeatures)
    {
        foreach (var feature in features)
        {
            if (feature.Reverse() is { } reversed)
            {
                reversedFeatures.Set(reversed);
            }
        }
    }
}
