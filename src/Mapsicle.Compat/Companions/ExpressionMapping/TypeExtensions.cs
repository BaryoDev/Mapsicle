using AutoMapper.Internal;

namespace AutoMapper.Extensions.ExpressionMapping
{
    internal static class TypeExtensions
    {
        private static readonly HashSet<Type> LiteralTypes = new HashSet<Type>
        {
            typeof(bool),
            typeof(DateTime),
            typeof(DateTimeOffset),
            typeof(TimeSpan),
            typeof(Guid),
            typeof(decimal),
            typeof(byte),
            typeof(short),
            typeof(int),
            typeof(long),
            typeof(float),
            typeof(double),
            typeof(char),
            typeof(sbyte),
            typeof(ushort),
            typeof(uint),
            typeof(ulong),
            typeof(string)
        };

        // By name, since netstandard2.0 has none of them and OData is not a dependency.
        private static readonly HashSet<string> LiteralTypeNames = new HashSet<string>
        {
            "System.DateOnly",
            "Microsoft.OData.Edm.Date",
            "System.TimeOnly",
            "Microsoft.OData.Edm.TimeOfDay"
        };

        public static bool IsLiteralType(this Type type)
        {
            if (type.IsNullableType())
                type = Nullable.GetUnderlyingType(type);

            return LiteralTypes.Contains(type) || LiteralTypeNames.Contains(type.FullName);
        }

        public static bool IsQueryableType(this Type type)
            => typeof(IQueryable).IsAssignableFrom(type);

        public static bool IsEnumerableType(this Type type)
            => type.IsGenericType && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

        public static Type GetGenericElementType(this Type type)
            => type.HasElementType ? type.GetElementType() : type.GetTypeInfo().GenericTypeArguments[0];

        public static Type ReplaceItemType(this Type targetType, Type oldType, Type newType)
        {
            if (targetType == oldType)
                return newType;

            if (targetType.IsGenericType)
            {
                var arguments = targetType.GetTypeInfo().GenericTypeArguments
                    .Select(argument => argument.ReplaceItemType(oldType, newType))
                    .ToArray();
                return targetType.GetGenericTypeDefinition().MakeGenericType(arguments);
            }

            return targetType;
        }
    }
}
