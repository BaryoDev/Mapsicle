using AutoMapper.Internal.Mappers;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Plans for a call to Map, which can name other types than those that end up mapped.</summary>
internal static class RequestPlans
{
    internal static LambdaExpression ForTypeMap(TypePair requested, TypeMap typeMap)
    {
        typeMap.CheckProjection();
        if (requested == typeMap.Types)
        {
            return typeMap.MapExpression;
        }
        var source = Parameter(requested.SourceType, "source");
        var destination = Parameter(requested.DestinationType, "typeMapDestination");
        var mapped = typeMap.Invoke(source, Unboxable(destination, typeMap.DestinationType));
        return Lambda(mapped.To(requested.DestinationType), source, destination, ExpressionTools.Context);
    }

    internal static LambdaExpression ForMapper(MapperConfiguration configuration, in MapRequest request, IObjectMapper mapper)
    {
        var (sourceType, destinationType) = request.RequestedTypes;
        var runtime = request.RuntimeTypes;
        var source = Parameter(sourceType, "source");
        var destination = Parameter(destinationType, "mapperDestination");
        var label = Constant(request);
        Expression body;
        if (mapper == null)
        {
            body = Throw(Call(MappingFailures.MissingMapMethod, label), runtime.DestinationType);
        }
        else
        {
            var mapped = mapper.MapExpression(configuration, configuration.GlobalProfile, request.MemberMap,
                source.To(runtime.SourceType), Unboxable(destination, runtime.DestinationType).To(runtime.DestinationType));
            var error = Parameter(typeof(Exception), "ex");
            body = TryCatch(mapped.To(destinationType), Catch(error,
                Throw(Call(MappingFailures.LabelTypesMethod, error, label), destinationType),
                Call(MappingFailures.ShouldLabelMethod, error, Constant(1))));
        }
        var guarded = ValueMapping.GuardNullSource(request.MemberMap?.Profile ?? configuration.GlobalProfile, source, destination, body, request.MemberMap);
        return Lambda(guarded, source, destination, ExpressionTools.Context);
    }

    // A null destination object standing for a value type cannot be unboxed.
    private static Expression Unboxable(Expression destination, Type runtimeType) =>
        !destination.Type.IsValueType && runtimeType.IsValueType ? Coalesce(destination, Default(runtimeType).To(destination.Type)) : destination;
}
