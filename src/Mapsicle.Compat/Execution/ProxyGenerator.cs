using System.Collections.Concurrent;
using System.Reflection.Emit;

namespace AutoMapper.Execution;

/// <summary>Emits classes: one implementing an interface that is a destination, or one holding a list of properties.</summary>
public static class ProxyGenerator
{
    private const int MaxTypeNameLength = 1023;
    private const string AssemblyName = "Mapsicle.Compat.Proxies";
    private const MethodAttributes Accessor = MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.Virtual;

    private static readonly EventInfo PropertyChanged = typeof(INotifyPropertyChanged).GetEvent(nameof(INotifyPropertyChanged.PropertyChanged));
    private static readonly ModuleBuilder Module =
        AssemblyBuilder.DefineDynamicAssembly(new(AssemblyName), AssemblyBuilderAccess.Run).DefineDynamicModule(AssemblyName);
    private static readonly ConcurrentDictionary<TypeDescription, Lazy<Type>> Types = new();

    /// <summary>A class implementing the interface with a field behind each property.</summary>
    public static Type GetProxyType(Type interfaceType) => Get(new(interfaceType, []));

    /// <summary>A class with these properties, the same one for the same properties in any order.</summary>
    public static Type GetSimilarType(Type sourceType, IEnumerable<PropertyDescription> additionalProperties) =>
        Get(new(sourceType, [.. additionalProperties.OrderBy(property => property.Name, StringComparer.Ordinal)]));

    private static Type Get(TypeDescription description) => Types.GetOrAdd(description, key => new(() =>
    {
        // Defining types in one module from several threads corrupts it.
        lock (Module)
        {
            return Emit(key);
        }
    })).Value;

    private static Type Emit(TypeDescription description)
    {
        var interfaceType = description.Type;
        var type = Module.DefineType(TypeName(description), TypeAttributes.Class | TypeAttributes.Sealed | TypeAttributes.Public, typeof(ProxyBase),
            interfaceType.IsInterface ? [interfaceType] : []);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var changed = typeof(INotifyPropertyChanged).IsAssignableFrom(interfaceType) ? EmitPropertyChanged(type) : null;
        var emitted = new Dictionary<string, Type>();
        foreach (var property in PropertiesOf(description))
        {
            if (!emitted.TryGetValue(property.Name, out var emittedType))
            {
                emitted.Add(property.Name, property.Type);
                EmitProperty(type, property, changed);
            }
            else if (emittedType != property.Type && (property.CanWrite || !property.Type.IsAssignableFrom(emittedType)))
            {
                throw new ArgumentException($"The interface has a conflicting property {property.Name}", nameof(interfaceType));
            }
        }
        return type.CreateTypeInfo().AsType();
    }

    private static string TypeName(TypeDescription description)
    {
        var name = $"Proxy_{description.Type.FullName}_{description.GetHashCode()}_{string.Join("_", description.AdditionalProperties.Select(property => property.Name))}";
        return name.Substring(0, Math.Min(MaxTypeNameLength, name.Length));
    }

    /// <summary>
    /// Writable properties first, so that when an interface repeats a property of a base interface
    /// without its setter, the one emitted has it.
    /// </summary>
    private static IEnumerable<PropertyDescription> PropertiesOf(TypeDescription description) => description.Type.GetInterfaces().Append(description.Type)
        .Where(type => type != typeof(INotifyPropertyChanged))
        .SelectMany(type => type.GetProperties())
        .Select(property => new PropertyDescription(property))
        .Concat(description.AdditionalProperties)
        .OrderByDescending(property => property.CanWrite);

    private static FieldBuilder EmitPropertyChanged(TypeBuilder type)
    {
        var field = type.DefineField(PropertyChanged.Name, typeof(PropertyChangedEventHandler), FieldAttributes.Private);
        EmitEventAccessor(PropertyChanged.AddMethod, typeof(Delegate).GetMethod(nameof(Delegate.Combine), [typeof(Delegate), typeof(Delegate)]));
        EmitEventAccessor(PropertyChanged.RemoveMethod, typeof(Delegate).GetMethod(nameof(Delegate.Remove)));
        return field;

        void EmitEventAccessor(MethodInfo declaration, MethodInfo change)
        {
            var method = type.DefineMethod(declaration.Name, Accessor | MethodAttributes.NewSlot, typeof(void), [typeof(PropertyChangedEventHandler)]);
            var il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, change);
            il.Emit(OpCodes.Castclass, typeof(PropertyChangedEventHandler));
            il.Emit(OpCodes.Stfld, field);
            il.Emit(OpCodes.Ret);
            type.DefineMethodOverride(method, declaration);
        }
    }

    private static void EmitProperty(TypeBuilder type, PropertyDescription description, FieldBuilder changed)
    {
        var name = description.Name;
        var field = type.DefineField($"<{name}>", description.Type, FieldAttributes.Private);
        var property = type.DefineProperty(name, PropertyAttributes.None, description.Type, null);
        var getter = type.DefineMethod("get_" + name, Accessor, description.Type, Type.EmptyTypes);
        var il = getter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Ret);
        property.SetGetMethod(getter);
        if (!description.CanWrite)
        {
            return;
        }
        var setter = type.DefineMethod("set_" + name, Accessor, typeof(void), [description.Type]);
        il = setter.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Stfld, field);
        if (changed != null)
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, changed);
            il.Emit(OpCodes.Ldstr, name);
            il.Emit(OpCodes.Call, ProxyBase.NotifyMethod);
        }
        il.Emit(OpCodes.Ret);
        property.SetSetMethod(setter);
    }
}

/// <summary>Base of every emitted class.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ProxyBase
{
    internal static readonly MethodInfo NotifyMethod = ExpressionTools.Method(typeof(ProxyBase), nameof(NotifyPropertyChanged));

    protected void NotifyPropertyChanged(PropertyChangedEventHandler handler, string method) => handler?.Invoke(this, new(method));
}

public readonly record struct TypeDescription(Type Type, PropertyDescription[] AdditionalProperties)
{
    public bool Equals(TypeDescription other) => Type == other.Type && AdditionalProperties.SequenceEqual(other.AdditionalProperties);
    public override int GetHashCode() => Compatibility.Combine(Type.GetHashCode(), Compatibility.Hash(AdditionalProperties));
}

[DebuggerDisplay("{Name}-{Type.Name}")]
public readonly record struct PropertyDescription(string Name, Type Type, bool CanWrite = true)
{
    public PropertyDescription(PropertyInfo property) : this(property.Name, property.PropertyType, property.CanWrite) { }
}
