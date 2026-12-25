using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Source written for AutoMapper 9 and 10. Version 11 moved some public types to other namespaces, and
/// the drop-in has them where version 14 does, so files that name one get the using they now need. The
/// checks of one map or one profile left the configuration then, and the drop-in has them in a namespace.
/// </summary>
internal static class EarlierAutoMapper
{
    private const string Core = "AutoMapper";
    private const string Configuration = "AutoMapper.Configuration";
    private const string OldMappers = "AutoMapper.Mappers";
    private const string Internal = "AutoMapper.Internal";
    private const string Mappers = "AutoMapper.Internal.Mappers";
    private const string EarlierVersions = "AutoMapper.EarlierVersions";
    private const string Check = "AssertConfigurationIsValid";

    private static readonly Dictionary<string, (string From, string To)> MovedTypes = new()
    {
        ["TypePair"] = (Core, Internal),
        ["TypeDetails"] = (Core, Internal),
        ["MapRequest"] = (Core, Internal),
        ["ICtorParamConfigurationExpression"] = (Core, Configuration),
        ["IPathConfigurationExpression"] = (Core, Configuration),
        ["ISourceMemberConfigurationExpression"] = (Core, Configuration),
        ["ConditionParameters"] = (Core, Configuration),
        ["ConfigurationValidator"] = (Core, Configuration),
        ["ValidationContext"] = (Core, Configuration),
        ["MapperConfigurationExpression"] = (Configuration, Core),
        ["IProfileConfiguration"] = (Configuration, Core),
        ["ObjectMapper"] = (Core, Mappers),
        ["AssignableMapper"] = (OldMappers, Mappers),
        ["CollectionMapper"] = (OldMappers, Mappers),
        ["ConvertMapper"] = (OldMappers, Mappers),
        ["EnumToEnumMapper"] = (OldMappers, Mappers),
        ["FromDynamicMapper"] = (OldMappers, Mappers),
        ["FromStringDictionaryMapper"] = (OldMappers, Mappers),
        ["NullableDestinationMapper"] = (OldMappers, Mappers),
        ["NullableSourceMapper"] = (OldMappers, Mappers),
        ["StringToEnumMapper"] = (OldMappers, Mappers),
        ["ToDynamicMapper"] = (OldMappers, Mappers),
        ["ToStringDictionaryMapper"] = (OldMappers, Mappers),
        ["TypeConverterMapper"] = (OldMappers, Mappers),
    };

    /// <summary>Members of the 9 and 10 configuration that version 11 took out with nothing in their place.</summary>
    private static readonly HashSet<string> Gone = ["BeforeSeal", "QueryableBinders", "QueryableResultConverters", "AddMemberConfiguration"];

    private static readonly HashSet<string> GoneTypes = ["IExpressionBinder", "IExpressionResultConverter", "AdvancedConfiguration"];

    public static IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        var sites = NewMembers.Find(context, project, Gone, name => name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
            .Concat(NewMembers.Find(context, project, GoneTypes, ImportsAutoMapper)).ToList();
        if (sites.Count > 0)
            yield return $"it uses members AutoMapper removed by version 11, which the drop-in does not have: {string.Join("; ", sites)}";

        var mappers = context.Sources.Mentioning([project], "MapExpression")
            .SelectMany(f => f.Root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "MapExpression" && m.ParameterList.Parameters.Count == 6
                    && Implements(m, "IObjectMapper", "IObjectMapperInfo"))
                .Select(m => context.Sources.Where(f, m)))
            .ToList();
        if (mappers.Count > 0)
            yield return $"it implements IObjectMapper as versions 9 and 10 declared it, and MapExpression takes five arguments since version 11: {string.Join("; ", mappers)}";
    }

    /// <summary>Version 12 gave naming conventions a Split method in place of a regular expression.</summary>
    public static IEnumerable<string> ConventionBlockers(MoveContext context, Project project)
    {
        var conventions = context.Sources.Mentioning([project], "SplittingExpression")
            .SelectMany(f => f.Root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Where(p => p.Identifier.ValueText == "SplittingExpression" && Implements(p, "INamingConvention"))
                .Select(p => context.Sources.Where(f, p)))
            .ToList();
        if (conventions.Count > 0)
            yield return $"it implements INamingConvention as versions before 12 declared it, with SplittingExpression where there is now a Split method: {string.Join("; ", conventions)}";
    }

    /// <summary>Such code builds and runs as before, so nothing else would point at the change.</summary>
    public static void NoteMappingNull(MoveContext context, IEnumerable<Project> projects)
    {
        var first = context.Sources.Mentioning(projects, "Map")
            .SelectMany(f => f.Root.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(MapsOntoAnObject).Select(c => context.Sources.Where(f, c)))
            .Order(StringComparer.Ordinal).FirstOrDefault();
        if (first is not null)
        {
            context.Report.Add(Core, FindingKind.Note, first,
                "Map(null, existing) returned null before version 12 and now returns existing unchanged, so code that checks the result of a call like this one for null no longer notices a null source: https://github.com/BaryoDev/Mapsicle/blob/main/docs/compat-differences.md#coming-from-9-to-13");
        }
    }

    /// <summary>Such code builds as before too, and reads null where it read a member.</summary>
    public static void NoteSourceMember(MoveContext context, IEnumerable<Project> projects)
    {
        var first = context.Sources.Mentioning(projects, "SourceMember")
            .SelectMany(f => f.Root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(n => n.Identifier.ValueText == "SourceMember" && IsRead(n) && ImportsAutoMapper(n))
                .Select(n => context.Sources.Where(f, n)))
            .Order(StringComparer.Ordinal).FirstOrDefault();
        if (first is not null)
        {
            context.Report.Add(Core, FindingKind.Note, first,
                "since version 12, PropertyMap.SourceMember is null when MapFrom takes a longer path, such as s => s.Customer.Name. It used to be the source member with the destination's name, if there is one: https://github.com/BaryoDev/Mapsicle/blob/main/docs/compat-differences.md#coming-from-9-to-13");
        }
    }

    /// <summary>Such code builds as before, and throws in a call without options, where the items were empty.</summary>
    public static void NoteItemsOfTheOptions(MoveContext context, IEnumerable<Project> projects)
    {
        var places = context.Sources.Mentioning(projects, "Items")
            .SelectMany(f => f.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(items => items is { Name.Identifier.ValueText: "Items", Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Options" } } && ImportsAutoMapper(items.Name))
                .Select(items => context.Sources.Where(f, items.Name)));
        foreach (var place in places.Distinct().Order(StringComparer.Ordinal))
        {
            context.Report.Add(Core, FindingKind.Note, place,
                "before version 12, context.Options.Items was empty in a call to Map without options. It now throws there. If such a call reaches this line, use context.TryGetItems(out var items): https://github.com/BaryoDev/Mapsicle/blob/main/docs/compat-differences.md#coming-from-9-to-13");
        }
    }

    /// <summary>Such code builds as before, and gives false or 0 where it gave the default it names.</summary>
    public static void NoteDefaultForNull(MoveContext context, IEnumerable<Project> projects)
    {
        var places = context.Sources.Mentioning(projects, "GetValueOrDefault")
            .SelectMany(f => f.Root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(call => call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "MapFrom" }
                    && call.ArgumentList.Arguments is [{ Expression: LambdaExpressionSyntax { ExpressionBody: { } body } }] && NamesADefaultOnItsChain(body))
                .Select(call => context.Sources.Where(f, ((MemberAccessExpressionSyntax)call.Expression).Name)));
        foreach (var place in places.Distinct().Order(StringComparer.Ordinal))
        {
            context.Report.Add(Core, FindingKind.Note, place,
                "since version 11, GetValueOrDefault with an argument at the end of MapFrom does not give that argument for a null. It gives false or 0. Write MapFrom(s => s.Active ?? true) for MapFrom(s => s.Active.GetValueOrDefault(true)): https://github.com/BaryoDev/Mapsicle/blob/main/docs/compat-differences.md#coming-from-9-to-13");
        }
    }

    private static bool NamesADefaultOnItsChain(ExpressionSyntax? body) => body switch
    {
        ParenthesizedExpressionSyntax inner => NamesADefaultOnItsChain(inner.Expression),
        CastExpressionSyntax cast => NamesADefaultOnItsChain(cast.Expression),
        MemberAccessExpressionSyntax access => NamesADefaultOnItsChain(access.Expression),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax called } call =>
            (called.Name.Identifier.ValueText == "GetValueOrDefault" && call.ArgumentList.Arguments.Count == 1) || NamesADefaultOnItsChain(called.Expression),
        _ => false,
    };

    private static bool IsRead(SimpleNameSyntax name)
        => name.Parent is MemberBindingExpressionSyntax || (name.Parent is MemberAccessExpressionSyntax access && access.Name == name);

    /// <summary>Judged by the shape of the call, since the types are not known here.</summary>
    private static bool MapsOntoAnObject(InvocationExpressionSyntax call)
    {
        var name = call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            _ => null,
        };
        return name?.Identifier.ValueText == "Map"
            && name is not GenericNameSyntax { TypeArgumentList.Arguments.Count: not 2 }
            && call.ArgumentList.Arguments is [{ Expression: not LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } }, { Expression: not (AnonymousFunctionExpressionSyntax or TypeOfExpressionSyntax) }, ..];
    }

    private static bool Implements(MemberDeclarationSyntax member, params string[] interfaces)
        => member.Parent is TypeDeclarationSyntax { BaseList: { } bases }
            && bases.Types.Any(b => interfaces.Any(i => b.Type.ToString() == i || b.Type.ToString() == "AutoMapper." + i));

    public static void Rewrite(MoveContext context, IReadOnlySet<Project> projects)
    {
        var seen = new HashSet<SourceFile>();
        foreach (var project in projects)
        {
            var everywhere = GlobalUsings(context, project);
            foreach (var file in context.Sources.Mentioning([project], [.. MovedTypes.Keys, Check]).Where(seen.Add))
                Rewrite(context, file, everywhere);
        }
    }

    private static void Rewrite(MoveContext context, SourceFile file, IReadOnlySet<string> everywhere)
    {
        var usings = file.Root.DescendantNodes().OfType<UsingDirectiveSyntax>().ToList();
        var imported = usings.SelectMany(Imported).Concat(everywhere).ToHashSet();
        var needed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (ChecksOneMapOrProfile(name) && !imported.Contains(EarlierVersions))
                needed.Add(EarlierVersions);
            if (!MovedTypes.TryGetValue(name.Identifier.ValueText, out var move))
                continue;
            // Without type arguments this is somebody's property, not the base class.
            if (name.Identifier.ValueText == "ObjectMapper" && name is not GenericNameSyntax)
                continue;
            switch (name.Parent)
            {
                case QualifiedNameSyntax qualified when qualified.Right == name:
                    if (qualified.Left.ToString() == move.From)
                        file.Edits.Replace(qualified.Left.SpanStart, qualified.Left.Span.End, move.To);
                    break;
                case MemberAccessExpressionSyntax access when access.Name == name:
                    if (access.Expression.ToString() == move.From)
                        file.Edits.Replace(access.Expression.SpanStart, access.Expression.Span.End, move.To);
                    break;
                default:
                    if (imported.Contains(move.From) && !imported.Contains(move.To))
                        needed.Add(move.To);
                    break;
            }
        }
        if (needed.Count == 0)
            return;
        var newLine = file.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (usings.LastOrDefault(u => u.GlobalKeyword.ValueText.Length == 0) is { } last)
        {
            var lineStart = file.Text.LastIndexOf('\n', Math.Max(0, last.SpanStart - 1)) + 1;
            var indent = file.Text[lineStart..last.SpanStart];
            if (!string.IsNullOrWhiteSpace(indent))
                indent = "";
            file.Edits.Insert(last.Span.End, string.Concat(needed.Select(n => $"{newLine}{indent}using {n};")));
        }
        else
        {
            file.Edits.Insert(file.Root.GetFirstToken().SpanStart, string.Concat(needed.Select(n => $"using {n};{newLine}")));
        }
        context.Report.Add(Core, FindingKind.Moved, context.Sources.Where(file, file.Root), $"using {string.Join(", ", needed)} is added, where version 11 moved something this file names");
    }

    /// <summary>The check of the whole configuration takes nothing, and is still where it was.</summary>
    private static bool ChecksOneMapOrProfile(SimpleNameSyntax name)
        => name.Identifier.ValueText == Check && IsRead(name)
            && (name is GenericNameSyntax || name.Parent!.Parent is InvocationExpressionSyntax { ArgumentList.Arguments.Count: > 0 } call && call.Expression == name.Parent);

    private static bool ImportsAutoMapper(SimpleNameSyntax name)
        => name.SyntaxTree.GetRoot().DescendantNodes().OfType<UsingDirectiveSyntax>().Any(u => u.Name?.ToString().StartsWith(Core, StringComparison.Ordinal) == true);

    private static HashSet<string> GlobalUsings(MoveContext context, Project project)
        => context.Sources.Mentioning([project], "global using")
            .SelectMany(f => f.Root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.GlobalKeyword.ValueText.Length > 0).SelectMany(Imported))
            .Concat(project.Files.SelectMany(f => f.Elements("Using")).Select(e => e.Attribute("Include")?.Value).OfType<string>())
            .ToHashSet();

    private static IEnumerable<string> Imported(UsingDirectiveSyntax directive)
        => directive.Alias is null && directive.StaticKeyword.ValueText.Length == 0 && directive.Name is { } name ? [name.ToString()] : [];
}
