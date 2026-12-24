namespace AutoMapper
{
    /// <summary>Adds a map from <see cref="SourceType"/> to the type it is placed on, found by AddMaps.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct, AllowMultiple = true)]
    public sealed class AutoMapAttribute(Type sourceType) : Attribute
    {
        public Type SourceType { get; } = sourceType;
        public bool ReverseMap { get; set; }
        public bool ConstructUsingServiceLocator { get; set; }
        public int MaxDepth { get; set; }
        public bool PreserveReferences { get; set; }
        public bool DisableCtorValidation { get; set; }
        public bool IncludeAllDerived { get; set; }
        public Type TypeConverter { get; set; }
        public bool AsProxy { get; set; }

        public void ApplyConfiguration(IMappingExpression mappingExpression)
        {
            When(ReverseMap, map => map.ReverseMap());
            When(ConstructUsingServiceLocator, map => map.ConstructUsingServiceLocator());
            When(MaxDepth > 0, map => map.MaxDepth(MaxDepth));
            When(PreserveReferences, map => map.PreserveReferences());
            When(DisableCtorValidation, map => map.DisableCtorValidation());
            When(IncludeAllDerived, map => map.IncludeAllDerived());
            When(TypeConverter != null, map => map.ConvertUsing(TypeConverter));
            When(AsProxy, map => map.AsProxy());

            void When(bool enabled, Action<IMappingExpression> apply)
            {
                if (enabled)
                {
                    apply(mappingExpression);
                }
            }
        }
    }
}

namespace AutoMapper.Configuration.Annotations
{
    /// <summary>Leaves the member alone.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class IgnoreAttribute : Attribute, IMemberConfigurationProvider
    {
        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression) => memberConfigurationExpression.Ignore();
    }

    /// <summary>Chooses the map from the runtime type of the value.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class MapAtRuntimeAttribute : Attribute, IMemberConfigurationProvider
    {
        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression) => memberConfigurationExpression.MapAtRuntime();
    }

    /// <summary>Members with a lower number are mapped first.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class MappingOrderAttribute(int value) : Attribute, IMemberConfigurationProvider
    {
        public int Value { get; } = value;
        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression) => memberConfigurationExpression.SetMappingOrder(Value);
    }

    /// <summary>The value to use when the source is null.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class NullSubstituteAttribute(object value) : Attribute, IMemberConfigurationProvider
    {
        public object Value { get; } = value;
        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression) => memberConfigurationExpression.NullSubstitute(Value);
    }

    /// <summary>Maps onto the value the member already holds.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class UseExistingValueAttribute : Attribute, IMemberConfigurationProvider
    {
        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression) => memberConfigurationExpression.UseDestinationValue();
    }

    /// <summary>
    /// The source member to use. Next to a <see cref="ValueConverterAttribute"/> or
    /// <see cref="ValueResolverAttribute"/> it names the member handed to that class instead.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class SourceMemberAttribute(string name) : Attribute, IMemberConfigurationProvider
    {
        public string Name { get; } = name;

        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression)
        {
            var member = memberConfigurationExpression.DestinationMember;
            if (!member.Has<ValueConverterAttribute>() && !member.Has<ValueResolverAttribute>())
            {
                memberConfigurationExpression.MapFrom(Name);
            }
        }

        internal static string For(IMemberConfigurationExpression expression) =>
            expression.DestinationMember.GetCustomAttribute<SourceMemberAttribute>()?.Name;
    }

    /// <summary>Converts the source member with this <see cref="IValueConverter{TSourceMember, TDestinationMember}"/>.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class ValueConverterAttribute(Type type) : Attribute, IMemberConfigurationProvider
    {
        public Type Type { get; } = type;

        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression)
        {
            if (SourceMemberAttribute.For(memberConfigurationExpression) is { } sourceMember)
            {
                memberConfigurationExpression.ConvertUsing(Type, sourceMember);
            }
            else
            {
                memberConfigurationExpression.ConvertUsing(Type);
            }
        }
    }

    /// <summary>
    /// Fills the member with this <see cref="IValueResolver{TSource, TDestination, TDestMember}"/> or
    /// <see cref="IMemberValueResolver{TSource, TDestination, TSourceMember, TDestMember}"/>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public sealed class ValueResolverAttribute(Type type) : Attribute, IMemberConfigurationProvider
    {
        public Type Type { get; } = type;

        public void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression)
        {
            if (SourceMemberAttribute.For(memberConfigurationExpression) is { } sourceMember)
            {
                memberConfigurationExpression.MapFrom(Type, sourceMember);
            }
            else
            {
                memberConfigurationExpression.MapFrom(Type);
            }
        }
    }
}
