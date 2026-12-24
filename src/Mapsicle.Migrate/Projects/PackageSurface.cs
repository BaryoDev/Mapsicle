using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Mapsicle.Migrate.Projects;

/// <summary>The names code can use from one or more assemblies: public types, and extension methods by the namespace that brings them in.</summary>
internal sealed class PackageSurface
{
    public HashSet<(string Namespace, string Name)> Types { get; } = [];
    public HashSet<(string Namespace, string Name)> Extensions { get; } = [];
    public HashSet<string> Namespaces { get; } = [];

    /// <summary>Reads the metadata only, so nothing in the assembly is loaded or run. Throws <see cref="BadImageFormatException"/> on anything else.</summary>
    public void Read(Stream assembly)
    {
        using var file = new PEReader(assembly, PEStreamOptions.PrefetchMetadata);
        if (!file.HasMetadata)
            throw new BadImageFormatException("the file holds no metadata");
        var reader = file.GetMetadataReader();
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public)
                continue;
            var space = reader.GetString(type.Namespace);
            AddType(space, reader.GetString(type.Name));
            if (!IsExtension(reader, type.GetCustomAttributes()))
                continue;
            foreach (var method in type.GetMethods().Select(reader.GetMethodDefinition))
            {
                if ((method.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public && IsExtension(reader, method.GetCustomAttributes()))
                    Extensions.Add((space, reader.GetString(method.Name)));
            }
        }
        // A type the assembly only passes on from another one, as netstandard.dll does with all of its own.
        foreach (var type in reader.ExportedTypes.Select(reader.GetExportedType).Where(t => t.IsForwarder && t.Implementation.Kind == HandleKind.AssemblyReference))
            AddType(reader.GetString(type.Namespace), reader.GetString(type.Name));
    }

    private void AddType(string space, string name)
    {
        Types.Add((space, name.Split('`')[0]));
        Namespaces.Add(space);
    }

    private static bool IsExtension(MetadataReader reader, CustomAttributeHandleCollection attributes)
    {
        foreach (var attribute in attributes.Select(reader.GetCustomAttribute))
        {
            var type = attribute.Constructor.Kind switch
            {
                HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
                _ => default,
            };
            if (type.Kind == HandleKind.TypeReference && reader.GetString(reader.GetTypeReference((TypeReferenceHandle)type).Name) == "ExtensionAttribute")
                return true;
        }
        return false;
    }
}
