using System.Reflection;
using System.Text.RegularExpressions;

namespace MappingProbe;

/// <summary>Names for types and errors that come out the same whichever library is loaded.</summary>
static class Names
{
    static readonly Regex AssemblyPart = new(@", [\w.\-]+, Version=[\d.]+, Culture=[\w\-]+, PublicKeyToken=\w+", RegexOptions.Compiled);
    static readonly Regex CompiledName = new(@"lambda_method\d*|(?<=Proxy)_?[0-9a-f\-]{32,36}", RegexOptions.Compiled);

    public static string Of(Type type)
    {
        if (type is null) return "none";
        if (type.IsArray) return Of(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        if (type.IsGenericParameter) return type.Name;
        if (type.Assembly.IsDynamic)
        {
            var faces = type.GetInterfaces().Where(face => face.Namespace != "System.ComponentModel").Select(Of).OrderBy(name => name, StringComparer.Ordinal);
            return "generated type for " + string.Join(" and ", faces.DefaultIfEmpty(Of(type.BaseType)));
        }
        if (type.Namespace == "System.Linq" && !type.IsPublic) return "lazy query of " + string.Join(", ", type.GetGenericArguments().Select(Of));
        var name = type.IsGenericType ? type.GetGenericTypeDefinition().FullName : type.FullName;
        return type.IsGenericType && !type.IsGenericTypeDefinition
            ? name + "<" + string.Join(", ", type.GetGenericArguments().Select(Of)) + ">"
            : name;
    }

    public static string Clean(string text) =>
        text is null ? "" : CompiledName.Replace(AssemblyPart.Replace(text, ""), "generated").Replace("\r\n", "\n");

    /// <summary>The type and message of an error and of everything inside it, one entry each.</summary>
    public static IEnumerable<string> Error(Exception error)
    {
        var path = "throws";
        for (var depth = 0; error != null && depth < 8; depth++, path += ".inner")
        {
            if (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
            yield return path + ".type\t" + Of(error.GetType());
            yield return path + ".message\t" + Clean(error.Message);
            error = error.InnerException;
        }
    }

    public static string Short(Exception error)
    {
        while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
        var message = Clean(error.Message).Trim();
        var line = message.IndexOf('\n') is var end and >= 0 ? message[..end] : message;
        return error.GetType().Name + ": " + (line.Length > 200 ? line[..200] : line);
    }

    /// <summary>Written with the simple assembly name only, so it can be read back in another build.</summary>
    public static string Write(Type type) => AssemblyVersion.Replace(type.AssemblyQualifiedName ?? type.FullName ?? type.Name, "");

    static readonly Regex AssemblyVersion = new(@", Version=[\d.]+, Culture=[\w\-]+, PublicKeyToken=\w+", RegexOptions.Compiled);

    public static ulong Hash(string text)
    {
        var hash = 14695981039346656037UL;
        foreach (var letter in text) hash = (hash ^ letter) * 1099511628211UL;
        return hash;
    }
}
