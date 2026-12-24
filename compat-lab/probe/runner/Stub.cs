using System.Reflection;

namespace MappingProbe;

/// <summary>Stands in for a dependency nobody registered. Every member answers the same thing each time it is asked.</summary>
public class Stub : DispatchProxy
{
    Type _face;
    int _depth;

    public static int Made;

    internal static object Of(Type face, int depth)
    {
        var create = typeof(DispatchProxy).GetMethods().Single(m => m.Name == "Create" && m.GetGenericArguments().Length == 2);
        var stub = create.MakeGenericMethod(face, typeof(Stub)).Invoke(null, null);
        ((Stub)stub)._face = face;
        ((Stub)stub)._depth = depth;
        Made++;
        return stub;
    }

    internal Type Face => _face;

    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        for (var i = 0; i < method.GetParameters().Length; i++)
        {
            var parameter = method.GetParameters()[i];
            if (parameter.IsOut) arguments[i] = Answer(parameter.ParameterType.GetElementType(), method.Name);
        }
        return method.ReturnType == typeof(void) ? null : Answer(method.ReturnType, method.Name);
    }

    object Answer(Type type, string name)
    {
        if (type == typeof(Task)) return Task.CompletedTask;
        if (type == typeof(ValueTask)) return default(ValueTask);
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
        {
            return typeof(Task).GetMethod(nameof(Task.FromResult)).MakeGenericMethod(type.GetGenericArguments()).Invoke(null, new[] { Answer(type.GetGenericArguments()[0], name) });
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            return Activator.CreateInstance(type, Answer(type.GetGenericArguments()[0], name));
        }
        return _depth >= 3 ? new Filler("stub " + name, Variant.Bare).Make(type, name, null, Filler.UsualBottom)
                           : new Filler("stub " + _face.FullName + name, Variant.Plain).Make(type, name, null, Filler.UsualBottom - 1);
    }
}
