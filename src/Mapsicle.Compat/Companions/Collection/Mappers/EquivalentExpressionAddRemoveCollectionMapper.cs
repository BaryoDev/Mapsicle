using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using AutoMapper.EquivalencyExpression;
using AutoMapper.Internal;
using AutoMapper.Internal.Mappers;
using static System.Linq.Expressions.Expression;
using static AutoMapper.Execution.ExpressionBuilder;

namespace AutoMapper.Mappers
{
    public class EquivalentExpressionAddRemoveCollectionMapper : IObjectMapper
    {
        private readonly CollectionMapper _collectionMapper = new CollectionMapper();

        public static TDestination Map<TSource, TSourceItem, TDestination, TDestinationItem>(TSource source, TDestination destination, ResolutionContext context, IEquivalentComparer equivalentComparer)
            where TSource : IEnumerable<TSourceItem>
            where TDestination : ICollection<TDestinationItem>
        {
            if (source == null || destination == null)
            {
                return destination;
            }

            var destList = destination.ToLookup(x => equivalentComparer.GetHashCode(x)).ToDictionary(x => x.Key, x => x.ToList());

            var items = source.Select(x =>
            {
                var sourceHash = equivalentComparer.GetHashCode(x);

                var item = default(TDestinationItem);
                if (destList.TryGetValue(sourceHash, out var itemList))
                {
                    item = itemList.FirstOrDefault(dest => equivalentComparer.IsEquivalent(x, dest));
                    if (item != null)
                    {
                        itemList.Remove(item);
                    }
                }
                return new { SourceItem = x, DestinationItem = item };
            });

            foreach (var keypair in items)
            {
                if (keypair.DestinationItem == null)
                {
                    destination.Add((TDestinationItem)context.Mapper.Map(keypair.SourceItem, null, typeof(TSourceItem), typeof(TDestinationItem)));
                }
                else
                {
                    context.Mapper.Map(keypair.SourceItem, keypair.DestinationItem);
                }
            }

            foreach (var removedItem in destList.SelectMany(x => x.Value))
            {
                destination.Remove(removedItem);
            }

            return destination;
        }

        private static readonly MethodInfo _mapMethodInfo = typeof(EquivalentExpressionAddRemoveCollectionMapper).GetRuntimeMethods().Single(x => x.IsStatic && x.Name == nameof(Map));

        public bool IsMatch(TypePair typePair)
        {
            return typeof(System.Collections.IEnumerable).IsAssignableFrom(typePair.SourceType)
                   && typePair.DestinationType.GetICollectionType() != null;
        }

        public Expression MapExpression(IGlobalConfiguration configurationProvider, ProfileMap profileMap, MemberMap memberMap,
            Expression sourceExpression, Expression destExpression)
        {
            var sourceType = ReflectionHelper.GetElementType(sourceExpression.Type);
            var destType = ReflectionHelper.GetElementType(destExpression.Type);

            var equivalencyExpression = this.GetEquivalentExpression(sourceType, destType, configurationProvider);
            if (equivalencyExpression == null)
            {
                return NextMapper(configurationProvider, new TypePair(sourceExpression.Type, destExpression.Type))
                    .MapExpression(configurationProvider, profileMap, memberMap, sourceExpression, destExpression);
            }

            var method = _mapMethodInfo.MakeGenericMethod(sourceExpression.Type, sourceType, destExpression.Type, destType);
            var map = Call(null, method, sourceExpression, destExpression, ContextParameter, Constant(equivalencyExpression));

            var notNull = NotEqual(destExpression, Constant(null));
            var collectionMapperExpression = _collectionMapper.MapExpression(configurationProvider, profileMap, memberMap, sourceExpression, destExpression);
            return Condition(notNull, map, Convert(collectionMapperExpression, destExpression.Type));
        }

        // Asked of this configuration every time. AutoMapper.Collection keeps the answer in a static field, so a
        // custom mapper added to one configuration goes on to map the same types in every other.
        private IObjectMapper NextMapper(IGlobalConfiguration configuration, TypePair typePair) =>
            configuration.GetMappers().SkipWhile(mapper => mapper != this).Skip(1).FirstOrDefault(mapper => mapper.IsMatch(typePair)) ?? _collectionMapper;
    }
}
