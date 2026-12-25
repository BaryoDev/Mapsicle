using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Mapsicle.SourceGen
{
    /// <summary>
    /// Emits a compile-time mapper for every pair declared with <c>[assembly: MapsicleGenerate]</c>.
    /// </summary>
    /// <remarks>
    /// This is a cache pre-loader, not a second engine. The runtime engine already separates how a
    /// mapper is made from how it is used: the first map of a pair builds a delegate, a cache holds
    /// it, and every later call just invokes it. So the generated code replaces the factory and
    /// nothing else, by handing a delegate to <c>Mapper.RegisterGenerated</c> from a module
    /// initializer. A pair nobody declares is untouched and still maps through the engine.
    ///
    /// The conversion rules it emits have to agree with the runtime cascade in
    /// <c>PropertyConversion</c>, which is a second implementation of the one thing CONTRIBUTING
    /// says must exist once. That is a deliberate and uncomfortable exception, so it is paid for
    /// with a conformance suite that runs one table of cases through both lanes and asserts they
    /// produce identical output. Any rule added here without a row in that table is the drift this
    /// project has already shipped twice.
    ///
    /// Only the rules the conformance suite covers are emitted. Anything else is refused with a
    /// diagnostic rather than guessed at, because a generated mapper that silently disagrees with
    /// the engine is worse than no generated mapper.
    ///
    /// The shape of the emitted code is load bearing, not cosmetic. Collection helpers keep the
    /// concrete element type in their parameter and index it, because widening the parameter to an
    /// interface makes foreach box the struct enumerator and dispatch through it. Measured on four
    /// collections of five items, that one habit costs 38.5 ns and 120 bytes, and it is the whole of
    /// why the nearest competitor measures 1.08 to 1.11 against hand written rather than 1.00.
    /// </remarks>
    [Generator(LanguageNames.CSharp)]
    public sealed class MapperGenerator : IIncrementalGenerator
    {
        private const string AttributeName = "Mapsicle.MapsicleGenerateAttribute";
        private const string GenerateAllAttributeName = "Mapsicle.MapsicleGenerateAllAttribute";

        private static readonly DiagnosticDescriptor CannotGenerate = new(
            id: "MSG001",
            title: "Mapsicle cannot generate this pair",
            messageFormat: "Cannot generate a mapper from '{0}' to '{1}': {2}. The pair still maps through the runtime engine.",
            category: "Mapsicle",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "A pair the generator refuses falls back to the runtime engine, so mapping still works. " +
                         "The warning exists because the declaration asked for something it did not get.");

        /// <summary>Reported for a pair found by scanning that could not be emitted.</summary>
        /// <remarks>
        /// Information rather than a warning, and the severity is the whole point. MSG001 answers a
        /// declaration you wrote, so a silent refusal there would be a broken promise. MSG002 answers
        /// a call site the generator went looking for on its own, so a refusal is worth knowing and
        /// not worth interrupting a build over.
        /// </remarks>
        private static readonly DiagnosticDescriptor NotGeneratedByScan = new(
            id: "MSG002",
            title: "Mapsicle did not generate a scanned pair",
            messageFormat: "Scanning found '{0}' into '{1}' but did not generate it: {2}. The pair maps through the runtime engine.",
            category: "Mapsicle",
            defaultSeverity: DiagnosticSeverity.Info,
            isEnabledByDefault: true,
            description: "MapsicleGenerateAll asks the generator to find pairs at call sites. One it cannot emit " +
                         "keeps working through the engine, and is reported as information because nothing asked " +
                         "for it by name.");

        /// <summary>Reported once when the project's language version is too old to emit for.</summary>
        /// <remarks>
        /// Generated code needs a module initializer and an unconstrained <c>TDest?</c>, and both
        /// arrived in C# 9. A netstandard2.0 project defaults to 7.3, and emitting there failed the
        /// build with CS8370 and CS8627 inside the generated files.
        /// </remarks>
        private static readonly DiagnosticDescriptor LanguageTooOld = new(
            id: "MSG003",
            title: "Mapsicle needs C# 9 to generate mappers",
            messageFormat: "Nothing was generated because this project compiles with C# {0} and generated mappers need C# 9 or later. Every pair still maps through the runtime engine. Set <LangVersion>9.0</LangVersion> or later to generate.",
            category: "Mapsicle",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "A project on netstandard2.0 or .NET Framework defaults to C# 7.3. The generator stands aside " +
                         "there and the runtime engine maps every pair, so the build and the call sites are unaffected.");

        /// <summary>Reported once when the referenced Mapsicle has the work limit but not the hook that counts for it.</summary>
        /// <remarks>
        /// The two packages are versioned together but nothing makes a project take both, and calling
        /// a hook the core does not have would fail the build inside a generated file. A core older
        /// than the limit has nothing to count for, so it is not reported.
        /// </remarks>
        private static readonly DiagnosticDescriptor CoreCannotCount = new(
            id: "MSG004",
            title: "Mapsicle is older than Mapsicle.SourceGen",
            messageFormat: "Mapper.MaxObjectsPerCall does not bound the mappers generated here, because the referenced Mapsicle is older than 2.7.1. They map as before. Update the Mapsicle package to the version of Mapsicle.SourceGen.",
            category: "Mapsicle",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true,
            description: "Generated code counts what it builds through a type Mapsicle has from 2.7.1. With an earlier " +
                         "Mapsicle the same mappers are generated without the count.");

        private const string CounterName = "Mapsicle.GeneratedMapCount";
        private const string Counter = "global::" + CounterName;
        private const string ModuleInitializerName = "System.Runtime.CompilerServices.ModuleInitializerAttribute";

        /// <summary>Wires the generator to the assembly's declared pairs.</summary>
        /// <param name="context">Supplied by Roslyn.</param>
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            // Every call site that could name a pair, gathered cheaply by syntax and resolved later.
            // The predicate has to be fast and allocation free: it runs on every node of every file
            // on every keystroke in the IDE, so it looks at the shape of the syntax and nothing else.
            var callSites = context.SyntaxProvider
                .CreateSyntaxProvider(
                    static (node, _) => IsMapToCall(node),
                    static (ctx, _) => ResolveCallSite(ctx))
                .Where(static pair => pair is not null)
                .Collect();

            var pairs = context.CompilationProvider
                .Combine(callSites)
                .Select(static (both, _) => ReadPairs(both.Left, both.Right));

            context.RegisterSourceOutput(pairs, static (spc, requested) =>
            {
                foreach (var diagnostic in requested.Diagnostics)
                {
                    spc.ReportDiagnostic(diagnostic);
                }

                if (requested.Plans.Count == 0) return;

                spc.AddSource(
                    "MapsicleGenerated.g.cs",
                    SourceText.From(Emit(requested.Plans, requested.NeedsModuleInitializer), Encoding.UTF8));
                spc.AddSource("MapsicleGeneratedExtensions.g.cs", SourceText.From(EmitExtensions(requested.Plans), Encoding.UTF8));
            });
        }

        /// <summary>Whether this node looks like <c>something.MapTo&lt;TDest&gt;()</c>.</summary>
        /// <remarks>
        /// Syntax only, and deliberately so. This predicate runs on every node of every file on every
        /// keystroke, so it may not touch the semantic model. Anything that gets past it is resolved
        /// properly in the next step, where being wrong is merely a discarded candidate.
        /// </remarks>
        private static bool IsMapToCall(SyntaxNode node)
        {
            if (node is not InvocationExpressionSyntax invocation) return false;
            if (invocation.Expression is not MemberAccessExpressionSyntax access) return false;
            if (access.Name is not GenericNameSyntax generic) return false;

            return generic.Identifier.ValueText == "MapTo" && generic.TypeArgumentList.Arguments.Count == 1;
        }

        /// <summary>Whether this resolved method is one of Mapsicle's own <c>MapTo</c> overloads.</summary>
        /// <remarks>
        /// Two owners count. The engine's own extensions live on <c>Mapsicle.Mapper</c>, and a call
        /// site in an assembly that has already been generated for binds to
        /// <c>MapsicleGeneratedExtensions</c> instead, which is this generator's own output and must
        /// keep resolving on the next compile or the pair would drop out.
        /// </remarks>
        private static bool IsMapsicleMapTo(IMethodSymbol method)
        {
            var owner = method.ReducedFrom?.ContainingType ?? method.ContainingType;
            if (owner is null) return false;

            var name = owner.ToDisplayString();
            return name == "Mapsicle.Mapper" || owner.Name == "MapsicleGeneratedExtensions";
        }

        /// <summary>The pair a call site names, or null when it does not name one this can use.</summary>
        /// <remarks>
        /// The receiver's static type is the source. A receiver typed <c>object</c> is exactly the
        /// case scanning cannot help with, because the real type is not known until the call happens,
        /// so it is skipped and the engine keeps it. A collection receiver is skipped too: the
        /// element pair is what would be generated and reading it from here would be guessing at
        /// which overload was chosen.
        /// </remarks>
        private static (INamedTypeSymbol Source, INamedTypeSymbol Destination)? ResolveCallSite(
            GeneratorSyntaxContext context)
        {
            var invocation = (InvocationExpressionSyntax)context.Node;
            var access = (MemberAccessExpressionSyntax)invocation.Expression;
            var generic = (GenericNameSyntax)access.Name;

            // The name is not enough. MapTo is an ordinary identifier and any library, framework or
            // local helper may declare one, so matching on it alone registered a Mapsicle mapper for
            // a call that had nothing to do with Mapsicle: someone else's
            // MapTo<ThingDto>(this Thing, bool) produced a Thing into ThingDto registration. Resolve
            // the method and check whose it is.
            if (context.SemanticModel.GetSymbolInfo(invocation).Symbol is not IMethodSymbol method) return null;
            if (!IsMapsicleMapTo(method)) return null;

            if (context.SemanticModel.GetSymbolInfo(generic.TypeArgumentList.Arguments[0]).Symbol
                is not INamedTypeSymbol destination)
            {
                return null;
            }

            var receiver = context.SemanticModel.GetTypeInfo(access.Expression).Type;

            if (receiver is not INamedTypeSymbol source) return null;
            if (source.SpecialType == SpecialType.System_Object) return null;
            if (IsEnumerable(source)) return null;

            return (source, destination);
        }

        // ---- reading the declarations ---------------------------------------------------------

        private readonly struct Requested
        {
            internal Requested(List<MapPlan> plans, List<Diagnostic> diagnostics, bool needsModuleInitializer = false)
            {
                Plans = plans;
                Diagnostics = diagnostics;
                NeedsModuleInitializer = needsModuleInitializer;
            }

            internal List<MapPlan> Plans { get; }
            internal List<Diagnostic> Diagnostics { get; }

            /// <summary>Set when the target has no <c>ModuleInitializerAttribute</c> this assembly can use.</summary>
            internal bool NeedsModuleInitializer { get; }
        }

        private static Requested ReadPairs(
            Compilation compilation,
            System.Collections.Immutable.ImmutableArray<(INamedTypeSymbol Source, INamedTypeSymbol Destination)?> scanned)
        {
            var plans = new List<MapPlan>();
            var diagnostics = new List<Diagnostic>();

            var marker = compilation.GetTypeByMetadataName(AttributeName);
            if (marker is null) return new Requested(plans, diagnostics);

            if (compilation is CSharpCompilation { LanguageVersion: < LanguageVersion.CSharp9 } old)
            {
                // Only when the assembly asked for something. The package can arrive through a
                // reference the author never looked at, and a warning about pairs nobody declared
                // is noise.
                if (AsksForGeneration(compilation, marker))
                {
                    diagnostics.Add(Diagnostic.Create(
                        LanguageTooOld, Location.None, old.LanguageVersion.ToDisplayString()));
                }

                return new Requested(plans, diagnostics);
            }

            // A copy already in this assembly's source is used as it stands, since a second one
            // would be a duplicate definition. A non-public copy in a referenced assembly is not
            // relied on, whether or not it happens to be visible from here.
            var initializer = compilation.GetTypeByMetadataName(ModuleInitializerName);
            var needsModuleInitializer = initializer is null
                || (initializer.DeclaredAccessibility != Accessibility.Public
                    && !SymbolEqualityComparer.Default.Equals(initializer.ContainingAssembly, compilation.Assembly));

            var counts = compilation.GetTypeByMetadataName(CounterName) is not null;

            var index = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var attribute in compilation.Assembly.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker)) continue;
                if (attribute.ConstructorArguments.Length != 2) continue;

                if (attribute.ConstructorArguments[0].Value is not INamedTypeSymbol source) continue;
                if (attribute.ConstructorArguments[1].Value is not INamedTypeSymbol destination) continue;

                var location = attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? Location.None;

                // Claimed before planning, so a declaration that is refused still owns the pair. It
                // did not, so a refused declaration reported MSG001 and then scanning found the same
                // pair and reported MSG002 as well: two diagnostics for one pair, the second of them
                // telling the author about something they had already been told.
                seen.Add(PairKey(source, destination));

                var plan = TryPlan(source, destination, index, counts, out var refusal);

                if (plan is null)
                {
                    diagnostics.Add(Diagnostic.Create(
                        CannotGenerate, location, source.ToDisplayString(), destination.ToDisplayString(), refusal));
                    continue;
                }

                plans.Add(plan);
                index++;
            }

            // Scanning only runs when the assembly asks for it. Without the attribute the scan
            // results are collected and thrown away, which costs a syntax walk and nothing else.
            var scanAll = compilation.GetTypeByMetadataName(GenerateAllAttributeName) is { } allMarker
                && compilation.Assembly.GetAttributes().Any(
                    a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, allMarker));

            foreach (var candidate in scanned
                         .Where(c => scanAll && c is not null)
                         .Select(c => c!.Value)
                         .OrderBy(c => c.Source.ToDisplayString(), StringComparer.Ordinal)
                         .ThenBy(c => c.Destination.ToDisplayString(), StringComparer.Ordinal))
            {
                var key = PairKey(candidate.Source, candidate.Destination);
                if (!seen.Add(key)) continue;

                var found = TryPlan(candidate.Source, candidate.Destination, index, counts, out var why);

                if (found is null)
                {
                    // Information, not a warning. Nobody asked for this pair by name, so a refusal
                    // is news rather than a broken promise, and one attribute should not fill a
                    // build log with notices about members the author never mentioned.
                    diagnostics.Add(Diagnostic.Create(
                        NotGeneratedByScan, Location.None,
                        candidate.Source.ToDisplayString(), candidate.Destination.ToDisplayString(), why));
                    continue;
                }

                plans.Add(found);
                index++;
            }

            if (!counts && plans.Any(p => p.BuildsMoreThanItsRoot)
                && compilation.GetTypeByMetadataName("Mapsicle.Mapper")?.GetMembers("MaxObjectsPerCall").Length > 0)
            {
                diagnostics.Add(Diagnostic.Create(CoreCannotCount, Location.None));
            }

            return new Requested(plans, diagnostics, needsModuleInitializer);
        }

        /// <summary>Whether the assembly carries either attribute that asks for generated mappers.</summary>
        private static bool AsksForGeneration(Compilation compilation, INamedTypeSymbol marker)
        {
            var allMarker = compilation.GetTypeByMetadataName(GenerateAllAttributeName);

            return compilation.Assembly.GetAttributes().Any(
                a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, marker)
                     || (allMarker is not null && SymbolEqualityComparer.Default.Equals(a.AttributeClass, allMarker)));
        }

        /// <summary>A stable key for a pair, so the two doors cannot emit it twice.</summary>
        private static string PairKey(INamedTypeSymbol source, INamedTypeSymbol destination) =>
            source.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
            + "|"
            + destination.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        // ---- planning ---------------------------------------------------------------------------

        /// <summary>The plan for one declared pair, or null with a reason it was refused.</summary>
        /// <remarks>
        /// Planning and refusing are the same walk, deliberately. They used to be two, and the pair
        /// was planned twice: once to decide whether it could be emitted and once to emit it. Two
        /// walks over the same members is two places for the answer to differ, and it is the shape
        /// that let a pair be accepted because some member matched while other members were quietly
        /// dropped.
        /// </remarks>
        private static MapPlan? TryPlan(
            INamedTypeSymbol source, INamedTypeSymbol destination, int index, bool counts, out string? refusal)
        {
            refusal = StructuralRefusal(source, destination);
            if (refusal != null) return null;

            var context = new PlanContext($"P{index}_", counts);

            // The declared pair is on the stack for the whole walk. Nothing opened it before, so a
            // member whose type re-entered the declared source type was not recognised as a cycle.
            var rootKey = Key(source, destination, HelperKind.Object);
            context.Open(rootKey);
            var assignments = PlanMembers(source, destination, context, out refusal);
            context.Close(rootKey);

            if (assignments is null) return null;

            if (assignments.Count == 0)
            {
                refusal = "no destination member could be matched to a readable source member";
                return null;
            }

            // A member marked [Obsolete(error: true)] cannot be touched by generated code. The
            // compiler reports CS0619 as an error, and #pragma warning disable does not suppress
            // errors, so emitting the assignment breaks the consumer's build inside a file they did
            // not write. Refusing the pair keeps the engine mapping it, which is what would have
            // happened without the declaration, so the two lanes still agree.
            var blocked = assignments
                .Select(a => ObsoleteAsError(source, a.SourceName) ?? ObsoleteAsError(destination, a.DestinationName))
                .FirstOrDefault(m => m != null);

            if (blocked != null)
            {
                refusal = $"'{blocked}' is marked [Obsolete] as an error, which generated code cannot reference";
                return null;
            }

            refusal = null;
            return new MapPlan(source, destination, assignments, context.Helpers.ToList(), $"{context.Prefix}Map", counts, context.Built);
        }

        /// <summary>Why this pair cannot be generated at all, before any member is looked at.</summary>
        private static string? StructuralRefusal(INamedTypeSymbol source, INamedTypeSymbol destination)
        {
            if (destination.IsAbstract) return "the destination is abstract";
            if (destination.TypeKind != TypeKind.Class) return "the destination is not a class";
            if (source.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return "the source is not a class or struct";
            if (destination.IsGenericType || source.IsGenericType) return "generic types are not generated yet";

            var hasParameterlessCtor = destination.InstanceConstructors
                .Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public);

            if (!hasParameterlessCtor) return "the destination has no public parameterless constructor";

            if (destination.DeclaredAccessibility != Accessibility.Public) return "the destination is not public";
            if (source.DeclaredAccessibility != Accessibility.Public) return "the source is not public";

            return null;
        }

        /// <summary>
        /// Every destination member the engine would fill, with the C# that fills it.
        /// </summary>
        /// <remarks>
        /// Returns null the moment one member cannot be emitted, because the pair is refused whole.
        /// Emitting a partial mapper would return less than the engine does for the same call, and
        /// silently: an Order with a widening id, an enum to string, a nested reference and a
        /// collection once matched on one nullable DateTime, filled that, and left the rest at their
        /// defaults. It returned an almost empty object and raised nothing.
        /// </remarks>
        private static List<Assignment>? PlanMembers(
            INamedTypeSymbol source, INamedTypeSymbol destination, PlanContext context, out string? refusal)
        {
            var readable = ReadableProperties(source);
            var assignments = new List<Assignment>();

            // The engine copies public fields on both sides. This emitter only walks properties, so a
            // pair with one would be generated short and return less than the engine for the same
            // call, silently. Refuse it instead. Verified: an ExtrasSrc with a public Note field
            // mapped to "from field" through the engine and to the empty string through generated
            // code, with no diagnostic.
            var runtimeOnly = RuntimeOnlyMember(source, destination);
            if (runtimeOnly != null)
            {
                refusal = $"'{runtimeOnly}' is a member the engine maps and this generator does not walk "
                        + "(a public field, or a collection with no setter that the engine fills in place); "
                        + "generating the pair would silently return less than the engine does";
                return null;
            }

            foreach (var destProp in Properties(destination))
            {
                if (destProp.IsIndexer) continue;
                if (destProp.SetMethod is null) continue;

                // Any setter, not just a public one. Reflection writes a private setter and
                // generated code cannot, so a member with one is a member the engine fills and this
                // would silently leave at its default.
                // [IgnoreMap] means leave the member alone, and it is a control rather than a
                // preference: section 6 of CLAUDE.md states it is honoured on every entry point, and
                // a generated extension is an entry point. Matching on name alone filled a member
                // the engine deliberately refuses, so declaring a pair silently turned the control
                // off. Skipped rather than refused, because skipping is exactly what the engine does.
                if (HasAttribute(destProp, "Mapsicle.IgnoreMapAttribute")) continue;

                // [MapFrom] names the source member, falling back to the destination's own name when
                // the named one does not exist. Without this the emitter read the wrong member, or
                // found nothing and generated the pair short.
                var primaryName = MapFromName(destProp) ?? destProp.Name;

                var match = readable.FirstOrDefault(p => string.Equals(p.Name, primaryName, StringComparison.OrdinalIgnoreCase))
                            ?? readable.FirstOrDefault(p => string.Equals(p.Name, destProp.Name, StringComparison.OrdinalIgnoreCase));

                if (destProp.SetMethod.DeclaredAccessibility != Accessibility.Public)
                {
                    if (match != null || FlattenedPath(destProp, readable) != null)
                    {
                        refusal = $"'{destProp.Name}' has a setter that is not public, which reflection can "
                                + "write and generated code cannot";
                        return null;
                    }

                    continue;
                }

                if (match != null)
                {
                    // Checked here rather than on the root pair's assignments, because a nested
                    // helper, an enum arm and a flattened leaf all emit references the root check
                    // never saw. The pragma in the preamble cannot help: it disables warnings and
                    // CS0619 is an error, so the consumer's build failed inside a generated file.
                    if (IsObsoleteAsError(match) || IsObsoleteAsError(destProp))
                    {
                        refusal = $"'{destProp.Name}' is marked [Obsolete] as an error, which generated "
                                + "code cannot reference";
                        return null;
                    }

                    var expression = Convert(match.Type, destProp.Type, $"source.@{match.Name}", context);

                    if (expression is null)
                    {
                        refusal = $"'{destProp.Name}' converts {Describe(match.Type)} into {Describe(destProp.Type)}, "
                                + "which the engine performs and this generator has no emitted rule for";
                        return null;
                    }

                    assignments.Add(new Assignment(destProp.Name, expression, match.Name));
                    continue;
                }

                // No member of that name, so the engine tries a flattened path: CustomerAddressCity
                // from Customer.Address.City. The search is the same one the cascade runs, longest
                // prefix first and four levels deep, because a different answer here is drift.
                var path = FlattenedPath(destProp, readable);
                if (path != null)
                {
                    if (IsObsoleteAsError(destProp) || path.Any(IsObsoleteAsError))
                    {
                        refusal = $"'{destProp.Name}' flattens through a member marked [Obsolete] as an "
                                + "error, which generated code cannot reference";
                        return null;
                    }

                    var expression = FlattenedExpression(path, destProp.Type, context);

                    if (expression is null)
                    {
                        refusal = $"'{destProp.Name}' flattens to {string.Join(".", path.Select(p => p.Name))}, "
                                + "and the conversion at the end of that path has no emitted rule";
                        return null;
                    }

                    assignments.Add(new Assignment(destProp.Name, expression, path[0].Name));
                }
            }

            // A required member the emitter did not assign is CS9035 in the consumer's build, inside
            // a file they did not write. The engine maps the pair and simply leaves the member at its
            // default, which reflection is allowed to do and an object initializer is not, so the
            // pair has to go back to the engine.
            var unassigned = Properties(destination).FirstOrDefault(
                p => p.IsRequired && !assignments.Any(a => string.Equals(a.DestinationName, p.Name, StringComparison.Ordinal)));

            if (unassigned != null)
            {
                refusal = $"'{unassigned.Name}' is required and nothing maps to it, and generated code "
                        + "cannot leave a required member unset the way reflection can";
                return null;
            }

            refusal = null;
            return assignments;
        }

        /// <summary>An order key that survives every enum backing type.</summary>
        /// <remarks>
        /// Converting to <c>long</c> threw <c>OverflowException</c> on a ulong-backed member above
        /// <c>long.MaxValue</c>, and a generator that throws contributes nothing: the build still
        /// succeeded, every declared pair in the assembly silently fell back, and no MSG001 said so.
        /// Unsigned also matches how <c>Enum.GetNames</c> orders a negative long.
        /// </remarks>
        private static ulong UnsignedKey(object? value) => value switch
        {
            ulong u => u,
            null => 0UL,
            _ => unchecked((ulong)System.Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)),
        };

        /// <summary>Whether the member, or a property it overrides, carries the attribute.</summary>
        /// <remarks>
        /// <c>GetAttributes</c> returns what is written on the symbol itself. Reflection, which the
        /// engine asks, also returns what is written on the property an override replaces. So an
        /// <c>[IgnoreMap]</c> on a virtual IsAdmin was honoured by the engine and dropped here the
        /// moment the destination overrode the property, and the generated mapper copied IsAdmin
        /// from the source. <c>[MapFrom]</c> was lost the same way and the decoy member was read.
        /// </remarks>
        private static bool HasAttribute(ISymbol symbol, string fullName) =>
            FindAttribute(symbol, fullName) is not null;

        /// <summary>The member name a <c>[MapFrom]</c> points at, or null.</summary>
        private static string? MapFromName(ISymbol symbol)
        {
            var attribute = FindAttribute(symbol, "Mapsicle.MapFromAttribute");

            if (attribute is null || attribute.ConstructorArguments.Length == 0) return null;

            return attribute.ConstructorArguments[0].Value as string;
        }

        /// <summary>The attribute nearest the symbol, walking up the properties it overrides.</summary>
        private static AttributeData? FindAttribute(ISymbol symbol, string fullName)
        {
            for (var current = symbol; current is not null; current = (current as IPropertySymbol)?.OverriddenProperty)
            {
                foreach (var attribute in current.GetAttributes())
                {
                    if (attribute.AttributeClass?.ToDisplayString() == fullName) return attribute;
                }
            }

            return null;
        }

        // ---- the conversion rules, in the cascade's order ----------------------------------------

        /// <summary>
        /// The C# that converts <paramref name="expression"/> from one type to another, or null.
        /// </summary>
        /// <remarks>
        /// The order matches <c>PropertyConversion.TryBuild</c> exactly, because the order is part of
        /// the rule: an enum into a string has to be caught by the string branch before the enum to
        /// enum branch sees it, and a nested class has to be caught before anything tries to format
        /// it. Reordering these silently changes what a member maps to.
        ///
        /// Null means refuse. It never means guess.
        /// </remarks>
        private static string? Convert(ITypeSymbol from, ITypeSymbol to, string expression, PlanContext context)
        {
            // Identical, or the destination is a base type of the source.
            if (SymbolEqualityComparer.Default.Equals(from, to)) return expression;

            var fromNullable = Underlying(from);
            var toNullable = Underlying(to);

            // int into int?, and the reference conversions the CLR already allows.
            if (fromNullable is null && toNullable != null
                && SymbolEqualityComparer.Default.Equals(from, toNullable))
            {
                return expression;
            }

            if (IsReferenceAssignable(from, to)) return expression;

            // A nested complex object. Excluded on both sides: a string is a class but mapping into
            // or out of it means formatting or parsing, not member by member mapping.
            if (IsMappable(from) && to.TypeKind == TypeKind.Class && !IsString(to))
            {
                return NestedCall(from, to, expression, context);
            }

            // A collection. Only the concrete shapes are emitted, because the loop is where the
            // speed is and a loop over an unknown shape cannot be indexed.
            if (CollectionCall(from, to, expression, context) is { } collection) return collection;

            if (IsString(to))
            {
                // Only an enum, and only because its invariant formatting and its ToString agree.
                // Everything else formats through CultureInfo.InvariantCulture in the cascade, and
                // re-deriving that here is exactly the drift this generator is on parole for.
                var sourceEnum = fromNullable ?? from;
                if (sourceEnum.TypeKind == TypeKind.Enum)
                {
                    return fromNullable is null
                        ? $"{expression}.ToString()"
                        : $"({expression}.HasValue ? {expression}.Value.ToString() : string.Empty)";
                }

                return null;
            }

            var fromEnum = fromNullable ?? from;
            var toEnum = toNullable ?? to;

            if (fromEnum.TypeKind == TypeKind.Enum && toEnum.TypeKind != TypeKind.Enum
                && IsIntOrLong(toEnum) && fromNullable is null && toNullable is null
                && EnumFits(fromEnum, toEnum))
            {
                return $"({Full(to)}){expression}";
            }

            // One enum into a different enum, matched by member name. The switch is resolved here,
            // while the file is generated, so the emitted code is a jump rather than a lookup.
            if (fromEnum.TypeKind == TypeKind.Enum && toEnum.TypeKind == TypeKind.Enum
                && !SymbolEqualityComparer.Default.Equals(fromEnum, toEnum))
            {
                return EnumCall(fromEnum, toEnum, from, to, expression, context);
            }

            if (Widening(fromEnum, toEnum))
            {
                if (fromNullable != null && toNullable != null) return $"({Full(to)}){expression}";
                if (fromNullable != null)
                {
                    return $"({expression}.HasValue ? ({Full(to)}){expression}.Value : default({Full(to)}))";
                }

                return $"({Full(to)}){expression}";
            }

            // DateTime into DateTimeOffset. The framework defines the conversion implicitly, and the
            // cascade leans on that, so the emitted cast is the same operator.
            if (IsNamed(fromEnum, "System.DateTime") && IsNamed(toEnum, "System.DateTimeOffset"))
            {
                if (fromNullable != null && toNullable != null)
                {
                    return $"({expression}.HasValue ? (global::System.DateTimeOffset?)(global::System.DateTimeOffset){expression}.Value : null)";
                }

                // A nullable DateTime into a non-nullable DateTimeOffset is declined by the cascade
                // on purpose, so the engine leaves the member at its default. Emitting the
                // conversion here made the generated lane fill a member the engine does not, which
                // is a rule learned without a row in the conformance table.
                if (fromNullable != null) return null;

                if (toNullable != null) return $"(global::System.DateTimeOffset?)(global::System.DateTimeOffset){expression}";

                return $"(global::System.DateTimeOffset){expression}";
            }

            // A nullable source into its non-nullable counterpart: null becomes the destination
            // default, which is what Expression.Coalesce does in the cascade.
            if (fromNullable != null && SymbolEqualityComparer.Default.Equals(fromNullable, to))
            {
                return $"({expression} ?? default({Full(to)}))";
            }

            return null;
        }

        /// <summary>Plans a nested pair and returns the call that maps it, or null if it cannot be.</summary>
        /// <remarks>
        /// A pair already open further up the stack is a cycle, and a cycle is refused. Generated
        /// code has no depth counter, so following one recurses until the stack ends, which is what
        /// the nearest competitor does: it aborts the process. The engine stops at a ceiling and
        /// returns, so emitting a mapper that dies is a lane that disagrees in the worst possible
        /// way. Refusing keeps the pair on the engine, which terminates.
        /// </remarks>
        private static string? NestedCall(
            ITypeSymbol from, ITypeSymbol to, string expression, PlanContext context, bool isElement = false)
        {
            if (from is not INamedTypeSymbol source || to is not INamedTypeSymbol destination) return null;
            if (StructuralRefusal(source, destination) != null) return null;

            var key = Key(source, destination, HelperKind.Object);

            // Whether the object is counted already: a list counts its elements before its loop.
            var counted = !context.Counts ? "" : isElement ? ", count, true" : ", count, false";

            if (context.IsCyclic(key)) return null;

            if (context.TryGetHelper(key, out var existing))
            {
                context.Build(existing.Builds);
                return $"{existing.Name}({expression}{counted})!";
            }

            var helper = context.Begin(key, HelperKind.Object, Full(source), Full(destination));
            helper.SourceCanBeDerived = CanBeDerived(source);
            var before = context.Built;
            context.Built = 1;
            var assignments = PlanMembers(source, destination, context, out _);
            helper.Builds = context.Built;
            context.Built = before;
            context.Build(helper.Builds);
            context.End(key);

            if (assignments is null || assignments.Count == 0)
            {
                context.Abandon(key);
                return null;
            }

            helper.Assignments.AddRange(assignments);
            return $"{helper.Name}({expression}{counted})!";
        }

        /// <summary>Plans a collection member and returns the call that maps it, or null.</summary>
        /// <remarks>
        /// Deliberately narrow: a source that is a <c>List&lt;T&gt;</c> or an array, into a
        /// destination <c>List&lt;U&gt;</c>. Those are the shapes that can be indexed, and indexing
        /// is the entire reason the emitted loop reaches hand written speed. Anything else is
        /// refused and stays on the engine rather than being emitted as a slower loop, because a
        /// generated mapper that is not faster is not worth the second implementation.
        /// </remarks>
        private static string? CollectionCall(ITypeSymbol from, ITypeSymbol to, string expression, PlanContext context)
        {
            var sourceElement = IndexableElement(from, out var sourceIsArray);
            if (sourceElement is null) return null;

            if (to is not INamedTypeSymbol { IsGenericType: true } list) return null;

            // The collection interfaces a List<T> satisfies, and ImmutableList<T>, are filled the way
            // the engine fills them: build the List<T>, then hand it over as the interface or copy it
            // into the immutable list. Anything else that is not a List<T> is refused.
            var wrap = CollectionWrap.None;
            switch (list.ConstructedFrom.ToDisplayString())
            {
                case "System.Collections.Generic.List<T>":
                    break;
                case "System.Collections.Generic.IList<T>":
                case "System.Collections.Generic.ICollection<T>":
                case "System.Collections.Generic.IEnumerable<T>":
                case "System.Collections.Generic.IReadOnlyList<T>":
                case "System.Collections.Generic.IReadOnlyCollection<T>":
                    wrap = CollectionWrap.Interface;
                    break;
                case "System.Collections.Immutable.ImmutableList<T>":
                    wrap = CollectionWrap.Immutable;
                    break;
                default:
                    return null;
            }

            var destElement = list.TypeArguments[0];
            var key = Key(sourceElement, destElement, HelperKind.List) + (sourceIsArray ? "[]" : "");

            // The same cycle check the object helper does. Without it a type holding a list of
            // itself escaped the refusal completely, because the re-entry never passed through an
            // object helper: Node with a List of Node emitted a list helper calling an object helper
            // calling the same list helper, with no counter anywhere. Cyclic data took the process
            // down with a stack overflow where the engine returned, and an acyclic chain deeper than
            // the engine's ceiling made the two lanes disagree.
            if (context.IsCyclic(key)) return null;

            context.Build(PlanContext.Unbounded);
            var count = context.Counts ? ", count" : "";

            if (context.TryGetHelper(key, out var existing))
            {
                return WrapCollection($"{existing.Name}({expression}{count})", wrap, to, context);
            }

            var helper = context.Begin(key, HelperKind.List, Full(sourceElement), Full(destElement));
            helper.SourceIsArray = sourceIsArray;
            helper.ElementSourceType = Full(sourceElement);
            helper.ElementDestinationType = Full(destElement);

            // The element rule is narrower than the member rule on purpose. The engine's element path
            // performs identity, reference assignment, a nested object map and a non-nullable enum
            // conversion, and nothing else, so running the full cascade here made generated lists
            // disagree with engine lists: a List of int into a List of long came back with the values
            // where the engine produced zeros. Anything outside that set refuses the pair.
            var element = ElementConvert(sourceElement, destElement, "item", context);
            context.End(key);

            if (element is null)
            {
                context.Abandon(key);
                return null;
            }

            helper.ElementExpression = element;
            return WrapCollection($"{helper.Name}({expression}{count})", wrap, to, context);
        }

        private enum CollectionWrap { None, Interface, Immutable }

        private static string WrapCollection(string call, CollectionWrap wrap, ITypeSymbol to, PlanContext context)
        {
            switch (wrap)
            {
                case CollectionWrap.Interface:
                    return $"({Full(to)}){call}";
                case CollectionWrap.Immutable:
                    // CreateRange throws on null, so a null list maps to null as the engine does.
                    var name = $"__list{context.NextTemp()}";
                    return $"({call} is {{ }} {name} ? global::System.Collections.Immutable.ImmutableList.CreateRange({name}) : null)";
                default:
                    return call;
            }
        }

        /// <summary>The conversion the engine's collection element path performs, or null.</summary>
        /// <remarks>
        /// Kept separate from <c>Convert</c> because the engine treats an element differently from a
        /// member. Widening, nullable lifting, enum to string and the nullable enum conversions all
        /// apply to a member and none of them apply to an element. Emitting them produced lists the
        /// engine would not produce, which contract 3 forbids whichever lane you think is right.
        /// </remarks>
        private static string? ElementConvert(ITypeSymbol from, ITypeSymbol to, string expression, PlanContext context)
        {
            // The engine maps each element into the destination element type, cannot construct an
            // interface, and leaves the element null. Passing the source instance through gave an
            // IThing[] into a List<IThing> its elements on the generated lane and nulls on the other.
            if (to.TypeKind == TypeKind.Interface) return null;

            // A mappable element is never passed through, identical type included. A List<Dog> into
            // a List<Animal> handed back the same Dog instances on the generated lane, and so did a
            // Tag[] into a List<Tag>, so mutating the DTO mutated the entity. The engine builds a
            // fresh element for both. A List<Tag> into a List<Tag> never gets here: the member is
            // assignable as it stands and both lanes hand over the same list.
            if (IsMappable(from) && to.TypeKind == TypeKind.Class && !IsString(to))
            {
                return NestedCall(from, to, expression, context, isElement: true);
            }

            if (SymbolEqualityComparer.Default.Equals(from, to)) return expression;

            if (IsReferenceAssignable(from, to)) return expression;

            if (from.TypeKind == TypeKind.Enum && to.TypeKind == TypeKind.Enum
                && Underlying(from) is null && Underlying(to) is null)
            {
                return EnumCall(from, to, from, to, expression, context);
            }

            if (IsMappable(from) && to.TypeKind == TypeKind.Class && !IsString(to))
            {
                return NestedCall(from, to, expression, context, isElement: true);
            }

            return null;
        }

        /// <summary>Plans the enum switch and returns the call, resolving names now rather than later.</summary>
        /// <summary>Plans the enum switch, or null when an arm cannot be referenced.</summary>
        private static string? EnumCall(
            ITypeSymbol fromEnum, ITypeSymbol toEnum, ITypeSymbol from, ITypeSymbol to,
            string expression, PlanContext context)
        {
            var key = Key(fromEnum, toEnum, HelperKind.Enum);

            if (!context.TryGetHelper(key, out var helper))
            {
                helper = context.Begin(key, HelperKind.Enum, Full(fromEnum), Full(toEnum));
                context.End(key);

                var fromUnderlying = ((INamedTypeSymbol)fromEnum).EnumUnderlyingType!;
                var toUnderlying = ((INamedTypeSymbol)toEnum).EnumUnderlyingType!;
                if (SymbolEqualityComparer.Default.Equals(fromUnderlying, toUnderlying) || Widening(fromUnderlying, toUnderlying))
                {
                    helper.PassThrough = $"({Full(toEnum)})({Full(toUnderlying)})({Full(fromUnderlying)})value";
                }

                // Ordered by value, because the engine matches against Enum.GetNames and that is
                // sorted by value, not by declaration. With two destination names differing only by
                // case the two lanes picked different members: BRAVO = 2 declared first won here
                // while Bravo = 1 won at runtime.
                var destFields = toEnum.GetMembers().OfType<IFieldSymbol>()
                    .Where(f => f.HasConstantValue)
                    .OrderBy(f => UnsignedKey(f.ConstantValue))
                    .ToList();

                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (var member in fromEnum.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue))
                {
                    // Claim the value before looking for a destination name, which is the order the
                    // runtime rule uses. Reversing the two disagrees on an alias whose first name is
                    // absent from the destination and whose second name is present: matching first
                    // would let the second name emit a case for a value the runtime rule had already
                    // spent on the first. The engine yields the default there, so this must too.
                    if (!seen.Add(member.ConstantValue?.ToString() ?? member.Name)) continue;

                    var match = destFields.FirstOrDefault(
                        f => string.Equals(f.Name, member.Name, StringComparison.OrdinalIgnoreCase));

                    // A defined value with no counterpart gets its own arm returning the default,
                    // because the default arm passes undefined values through.
                    if (match is null)
                    {
                        if (IsObsoleteAsError(member))
                        {
                            helper.HasBlockedMember = true;
                            return null;
                        }

                        helper.Assignments.Add(new Assignment(null!, member.Name, member.Name));
                        continue;
                    }

                    // A switch arm names both enum members, so both have to be referenceable. An
                    // obsolete-as-error member here breaks the consumer's build the same way a
                    // property does, and the root check never looked at enum fields at all.
                    if (IsObsoleteAsError(member) || IsObsoleteAsError(match))
                    {
                        helper.HasBlockedMember = true;
                        return null;
                    }

                    helper.Assignments.Add(new Assignment(match.Name, member.Name, member.Name));
                }
            }

            if (helper.HasBlockedMember) return null;

            var fromNullable = Underlying(from);
            var toNullable = Underlying(to);

            if (fromNullable is null) return toNullable is null ? $"{helper.Name}({expression})" : $"({Full(to)}){helper.Name}({expression})";

            var mapped = $"{helper.Name}({expression}.Value)";
            return toNullable is null
                ? $"({expression}.HasValue ? {mapped} : default({Full(to)}))"
                : $"({expression}.HasValue ? ({Full(to)}){mapped} : null)";
        }

        // ---- flattening -------------------------------------------------------------------------

        /// <summary>
        /// The path <c>CustomerAddressCity</c> resolves to, or null when there is not one.
        /// </summary>
        /// <remarks>
        /// A transcription of <c>PropertyConversion.Descend</c>, including the parts that look
        /// arbitrary. Longest prefix first, so <c>Address</c> beats <c>A</c> when both are properties
        /// and the name is <c>AddressCity</c>; without it the answer depends on the order members
        /// come back in. Four levels, matching <c>MaxFlattenDepth</c>. A whole name consumed at depth
        /// zero is an ordinary member match rather than flattening and is skipped here.
        /// </remarks>
        private const int MaxFlattenDepth = 4;

        private static List<IPropertySymbol>? FlattenedPath(IPropertySymbol destProp, List<IPropertySymbol> sourceProps)
        {
            var path = new List<IPropertySymbol>();
            return Descend(destProp.Name, destProp.Type, sourceProps, path, 0) ? path : null;
        }

        private static bool Descend(
            string remainingName, ITypeSymbol destType, List<IPropertySymbol> candidates,
            List<IPropertySymbol> path, int depth)
        {
            if (depth >= MaxFlattenDepth) return false;

            foreach (var candidate in candidates
                         .Where(p => remainingName.StartsWith(p.Name, StringComparison.OrdinalIgnoreCase))
                         .OrderByDescending(p => p.Name.Length))
            {
                var remainder = remainingName.Substring(candidate.Name.Length);

                if (remainder.Length == 0)
                {
                    if (depth == 0) continue;
                    if (!IsAssignableForFlattening(candidate.Type, destType)) continue;

                    path.Add(candidate);
                    return true;
                }

                if (!CanDescendInto(candidate.Type)) continue;

                path.Add(candidate);
                if (Descend(remainder, destType, ReadableProperties(candidate.Type), path, depth + 1))
                {
                    return true;
                }

                path.RemoveAt(path.Count - 1);
            }

            return false;
        }

        /// <summary>The expression for a flattened path, guarded at every hop that can be null.</summary>
        /// <remarks>
        /// Every intermediate is checked, because any of them can be null and the engine yields the
        /// destination default rather than throwing. A guard the engine has and this does not is a
        /// NullReferenceException thrown from inside generated code the consumer did not write.
        /// </remarks>
        private static string? FlattenedExpression(
            List<IPropertySymbol> path, ITypeSymbol destType, PlanContext context)
        {
            var leaf = path[path.Count - 1];
            var access = "source" + string.Concat(path.Select(p => $".@{p.Name}"));

            var converted = FlattenLeafConvert(leaf.Type, destType, access);
            if (converted is null) return null;

            var guards = new List<string>();
            var walked = "source";

            for (var i = 0; i < path.Count - 1; i++)
            {
                walked += $".@{path[i].Name}";
                if (path[i].Type.IsReferenceType) guards.Add($"{walked} is null");
            }

            if (guards.Count == 0) return converted;

            return $"({string.Join(" || ", guards)} ? default({Full(destType)}) : {converted})";
        }

        /// <summary>The conversion the engine performs at the end of a flattened path, or null.</summary>
        /// <remarks>
        /// Narrower than <c>Convert</c>, and it has to be. The engine's leaf rule is
        /// <c>to.IsAssignableFrom(from)</c> plus lossless widening on the RAW declared types, so an
        /// <c>int?</c> leaf into a <c>long</c> destination finds no path and the member is left at
        /// its default. Running the member cascade here unwrapped the nullable first and filled a
        /// member the engine does not, which is the mirror image of the skip this file already had.
        ///
        /// Assignability is deliberately conservative: anything this cannot prove returns null,
        /// which refuses the pair and sends it to the engine. Refusing costs speed, never data.
        /// </remarks>
        private static string? FlattenLeafConvert(ITypeSymbol from, ITypeSymbol to, string expression)
        {
            if (SymbolEqualityComparer.Default.Equals(from, to)) return expression;
            if (IsReferenceAssignable(from, to)) return expression;

            // int into int?, which reflection's IsAssignableFrom allows through its Nullable case.
            if (SymbolEqualityComparer.Default.Equals(Underlying(to), from)) return expression;

            // Lossless widening, on the raw types, matching IsLosslessNumericWidening.
            if (Widening(from, to)) return $"({Full(to)}){expression}";

            return null;
        }

        private static bool CanDescendInto(ITypeSymbol type) =>
            type.TypeKind == TypeKind.Class && !IsString(type) && !IsEnumerable(type);

        /// <summary>Whether the leaf of a flattened path can be assigned to the destination.</summary>
        /// <remarks>
        /// This has to be at least as generous as the engine's version, which is
        /// <c>to.IsAssignableFrom(from)</c> plus lossless widening. It was narrower: it missed the
        /// nullable lift, so <c>int</c> into <c>int?</c> found no path here while the engine found
        /// one, and a missing path is a silent skip rather than a refusal. The member came back null
        /// while the engine filled it, with no diagnostic.
        ///
        /// Anything the engine's search finds and this one does not lands in that same hole, because
        /// no path is indistinguishable from "the engine would not map it either". Widen this before
        /// assuming a flattening difference is harmless.
        /// </remarks>
        /// <summary>Whether a name-complete path counts as a candidate leaf.</summary>
        /// <remarks>
        /// Deliberately permissive, and the permissiveness is the fix. This used to mirror the
        /// engine's assignability test, and being even slightly narrower was silently dangerous: a
        /// leaf the engine could assign and this could not produced no path at all, and no path is
        /// indistinguishable from "there was nothing to map", so the member was skipped rather than
        /// refused. Variance found that hole, a List of string leaf into an IEnumerable of object
        /// destination, and any future difference would have found it again.
        ///
        /// So the name match alone makes a candidate, and <c>Convert</c> decides whether it can be
        /// emitted. A leaf it cannot emit returns null from <c>FlattenedExpression</c>, which
        /// refuses the pair. Refusing costs speed; skipping costs data.
        /// </remarks>
        private static bool IsAssignableForFlattening(ITypeSymbol from, ITypeSymbol to) => true;

        // ---- symbols ----------------------------------------------------------------------------

        private static List<IPropertySymbol> ReadableProperties(ITypeSymbol type) =>
            Properties(type)
                .Where(p => !p.IsIndexer && p.GetMethod is { DeclaredAccessibility: Accessibility.Public })
                .ToList();

        /// <summary>A member the engine fills that this emitter never looks at, or null.</summary>
        /// <remarks>
        /// Two kinds. A public field, because the engine copies fields and this walks properties. And
        /// a destination collection property with no setter, because the engine fills those in place
        /// through <c>CopyInto</c> and generated code cannot assign them at all.
        ///
        /// Both were reproduced before this existed: the field arrived empty and the collection
        /// arrived with zero items, in both cases while the engine filled them, and in both cases
        /// with no diagnostic to say so. That is the exact failure the whole refuse-the-pair rule is
        /// for, so it is a refusal rather than a silent skip.
        /// </remarks>
        private static string? RuntimeOnlyMember(INamedTypeSymbol source, INamedTypeSymbol destination)
        {
            var sourceNames = new HashSet<string>(
                Members(source).Select(m => m.Name), StringComparer.OrdinalIgnoreCase);

            var sourceProperties = new HashSet<string>(
                ReadableProperties(source).Select(p => p.Name), StringComparer.OrdinalIgnoreCase);

            foreach (var member in Members(destination))
            {
                if (!sourceNames.Contains(member.Name)) continue;

                // The engine leaves an [IgnoreMap] member alone on both of these paths, so there is
                // nothing the emitter would miss and no reason to refuse the pair.
                if (HasAttribute(member, "Mapsicle.IgnoreMapAttribute")) continue;

                if (member is IFieldSymbol { IsConst: false, IsStatic: false }) return member.Name;

                if (member is IPropertySymbol { IsIndexer: false, SetMethod: null } getterOnly
                    && IsFillableCollection(getterOnly.Type))
                {
                    return member.Name;
                }

                // A destination property whose only source is a public field. The emitter reads
                // properties, so it found nothing and generated the pair without the member while
                // the engine copied it across the kinds.
                if (member is IPropertySymbol { IsIndexer: false } prop
                    && prop.SetMethod is not null
                    && !sourceProperties.Contains(member.Name))
                {
                    return member.Name;
                }
            }

            return null;
        }

        /// <summary>Every public instance member of either kind, most derived declaration only.</summary>
        private static IEnumerable<ISymbol> Members(ITypeSymbol type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var current = type; current is not null; current = current.BaseType)
            {
                if (current.SpecialType == SpecialType.System_Object) yield break;

                foreach (var member in current.GetMembers())
                {
                    if (member.IsStatic) continue;
                    if (member.DeclaredAccessibility != Accessibility.Public) continue;
                    if (member is not (IPropertySymbol or IFieldSymbol)) continue;
                    if (!seen.Add(member.Name)) continue;
                    yield return member;
                }
            }
        }

        /// <summary>Whether the engine might fill this getter-only member in place.</summary>
        /// <remarks>
        /// Might, not would. The engine's own test is that the declared type is generic and has an
        /// element type, and it then attempts the fill against whatever the getter returns. Matching
        /// that exactly is what keeps the two lanes together: requiring <c>ICollection&lt;T&gt;</c>
        /// among the declared interfaces was narrower, so a member declared <c>IEnumerable&lt;T&gt;</c>
        /// and backed by a <c>List&lt;T&gt;</c> did not trigger the refusal, the pair generated, and
        /// the generated mapper left it empty while the engine filled it.
        ///
        /// Erring wide is free here. A refusal costs speed and never correctness.
        /// </remarks>
        private static bool IsFillableCollection(ITypeSymbol type)
        {
            if (IsString(type)) return false;

            // The declared type does not have to be generic itself. The engine finds the element
            // through the interfaces, so a getter-only member declared as a non-generic subclass of
            // Collection<T> is filled, and requiring IsGenericType here meant the pair generated
            // without it. Erring wide only costs a refusal.
            if (type is INamedTypeSymbol { IsGenericType: true } named
                && named.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)
            {
                return true;
            }

            return type.AllInterfaces.Any(
                i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
        }

        /// <summary>Every public instance property, most derived declaration only.</summary>
        /// <remarks>
        /// The walk goes from the type down its base chain, so an override and the virtual property
        /// it overrides both appear. Emitting both puts the same member in one object initializer
        /// twice and the consumer's build fails with CS1912, inside a generated file they did not
        /// write and cannot edit. The most derived declaration wins because it is the one reached
        /// first, and a name seen once is not yielded again.
        ///
        /// Name rather than symbol identity, because <c>new</c> shadowing produces two unrelated
        /// symbols with the same name and the same problem.
        /// </remarks>
        private static IEnumerable<IPropertySymbol> Properties(ITypeSymbol type)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            for (var current = type; current is not null; current = current.BaseType)
            {
                if (current.SpecialType == SpecialType.System_Object) yield break;

                foreach (var member in current.GetMembers().OfType<IPropertySymbol>())
                {
                    if (member.IsStatic) continue;
                    if (member.DeclaredAccessibility != Accessibility.Public) continue;
                    if (!seen.Add(member.Name)) continue;
                    yield return member;
                }
            }
        }

        /// <summary>The element type when the source can be indexed, otherwise null.</summary>
        private static ITypeSymbol? IndexableElement(ITypeSymbol type, out bool isArray)
        {
            isArray = false;

            if (type is IArrayTypeSymbol { IsSZArray: true } array)
            {
                isArray = true;
                return array.ElementType;
            }

            if (type is INamedTypeSymbol { IsGenericType: true } named
                && named.ConstructedFrom.ToDisplayString() == "System.Collections.Generic.List<T>")
            {
                return named.TypeArguments[0];
            }

            return null;
        }

        private static ITypeSymbol? Underlying(ITypeSymbol type) =>
            type is INamedTypeSymbol { IsGenericType: true, OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } n
                ? n.TypeArguments[0]
                : null;

        private static bool IsString(ITypeSymbol type) => type.SpecialType == SpecialType.System_String;

        private static bool IsNamed(ITypeSymbol type, string fullName) => type.ToDisplayString() == fullName;

        private static bool IsIntOrLong(ITypeSymbol type) =>
            type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64;

        /// <summary>Whether every value of the enum's underlying type fits, matching <c>IsEnumToIntegerAllowed</c>.</summary>
        private static bool EnumFits(ITypeSymbol enumType, ITypeSymbol target)
        {
            var underlying = (enumType as INamedTypeSymbol)?.EnumUnderlyingType;
            if (underlying is null) return false;

            return SymbolEqualityComparer.Default.Equals(underlying, target) || Widening(underlying, target);
        }

        private static bool IsEnumerable(ITypeSymbol type) =>
            type.SpecialType == SpecialType.System_String
            || type.AllInterfaces.Any(i => i.SpecialType == SpecialType.System_Collections_IEnumerable)
            || type.SpecialType == SpecialType.System_Collections_IEnumerable;

        /// <summary>A source worth mapping member by member: a class or interface that is not a string.</summary>
        private static bool IsMappable(ITypeSymbol type) =>
            type.TypeKind is TypeKind.Class or TypeKind.Interface && !IsString(type) && !IsEnumerable(type);

        /// <summary>Whether a variable of this type can hold an instance of some other type.</summary>
        private static bool CanBeDerived(ITypeSymbol type) =>
            type.TypeKind == TypeKind.Interface || (type.TypeKind == TypeKind.Class && !type.IsSealed);

        private static bool IsReferenceAssignable(ITypeSymbol from, ITypeSymbol to)
        {
            if (to.TypeKind == TypeKind.Interface)
            {
                return from.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, to));
            }

            for (var current = from.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current, to)) return true;
            }

            return false;
        }

        /// <summary>The widening table, transcribed from <c>PropertyConversion.WideningTargets</c>.</summary>
        private static bool Widening(ITypeSymbol from, ITypeSymbol to)
        {
            if (SymbolEqualityComparer.Default.Equals(from, to)) return false;
            if (!WideningTargets.TryGetValue(from.SpecialType, out var targets)) return false;
            return Array.IndexOf(targets, to.SpecialType) >= 0;
        }

        private static readonly Dictionary<SpecialType, SpecialType[]> WideningTargets = new()
        {
            [SpecialType.System_SByte] = new[] { SpecialType.System_Int16, SpecialType.System_Int32, SpecialType.System_Int64, SpecialType.System_Single, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_Byte] = new[] { SpecialType.System_Int16, SpecialType.System_UInt16, SpecialType.System_Int32, SpecialType.System_UInt32, SpecialType.System_Int64, SpecialType.System_UInt64, SpecialType.System_Single, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_Int16] = new[] { SpecialType.System_Int32, SpecialType.System_Int64, SpecialType.System_Single, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_UInt16] = new[] { SpecialType.System_Int32, SpecialType.System_UInt32, SpecialType.System_Int64, SpecialType.System_UInt64, SpecialType.System_Single, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_Int32] = new[] { SpecialType.System_Int64, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_UInt32] = new[] { SpecialType.System_Int64, SpecialType.System_UInt64, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_Int64] = new[] { SpecialType.System_Decimal },
            [SpecialType.System_UInt64] = new[] { SpecialType.System_Decimal },
            [SpecialType.System_Char] = new[] { SpecialType.System_UInt16, SpecialType.System_Int32, SpecialType.System_UInt32, SpecialType.System_Int64, SpecialType.System_UInt64, SpecialType.System_Single, SpecialType.System_Double, SpecialType.System_Decimal },
            [SpecialType.System_Single] = new[] { SpecialType.System_Double },
            [SpecialType.System_Decimal] = new[] { SpecialType.System_Double },
        };

        private static string Full(ITypeSymbol type) =>
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        private static string Describe(ITypeSymbol type) => type.ToDisplayString();

        private static string Key(ITypeSymbol from, ITypeSymbol to, HelperKind kind) =>
            $"{kind}|{Full(from)}|{Full(to)}";

        /// <summary>Whether this member is marked obsolete as an error.</summary>
        /// <remarks>
        /// Takes the symbol rather than a type and a name. The name based version could only be
        /// asked about the root pair, so an obsolete member on a nested type, on an enum reached
        /// through a switch arm, or partway along a flattened path was emitted and broke the
        /// consumer's build with CS0619 inside a file they did not write.
        /// </remarks>
        private static bool IsObsoleteAsError(ISymbol member)
        {
            foreach (var attribute in member.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != "System.ObsoleteAttribute") continue;

                if (attribute.ConstructorArguments.Length > 1
                    && attribute.ConstructorArguments[1].Value is true)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The member's name when it is obsolete as an error, otherwise null.</summary>
        private static string? ObsoleteAsError(INamedTypeSymbol type, string memberName)
        {
            var member = Properties(type).FirstOrDefault(
                p => string.Equals(p.Name, memberName, StringComparison.OrdinalIgnoreCase));

            if (member is null) return null;

            foreach (var attribute in member.GetAttributes())
            {
                if (attribute.AttributeClass?.ToDisplayString() != "System.ObsoleteAttribute") continue;

                var isError = attribute.ConstructorArguments.Length > 1
                              && attribute.ConstructorArguments[1].Value is true;

                if (isError) return member.Name;
            }

            return null;
        }

        // ---- plan data --------------------------------------------------------------------------

        /// <summary>One destination member and the C# that fills it, relative to a local called <c>source</c>.</summary>
        private readonly struct Assignment
        {
            internal Assignment(string destinationName, string expression, string sourceName)
            {
                DestinationName = destinationName;
                Expression = expression;
                SourceName = sourceName;
            }

            internal string DestinationName { get; }

            /// <summary>The expression, already carrying any conversion or helper call.</summary>
            internal string Expression { get; }

            /// <summary>The source member the value started from, for the obsolete check.</summary>
            internal string SourceName { get; }
        }

        private enum HelperKind { Object, List, Enum }

        /// <summary>A static method the emitted file needs: one per nested pair, one per element pair.</summary>
        private sealed class Helper
        {
            internal Helper(string name, HelperKind kind, string sourceType, string destinationType)
            {
                Name = name;
                Kind = kind;
                SourceType = sourceType;
                DestinationType = destinationType;
                Assignments = new List<Assignment>();
            }

            internal string Name { get; }
            internal HelperKind Kind { get; }
            internal string SourceType { get; }
            internal string DestinationType { get; }
            internal List<Assignment> Assignments { get; }

            /// <summary>The enum switch's default arm when the number fits the destination.</summary>
            internal string? PassThrough { get; set; }

            internal string? ElementExpression { get; set; }
            /// <summary>Set when a member this helper must emit cannot be referenced.</summary>
            internal bool HasBlockedMember { get; set; }

            internal string? ElementSourceType { get; set; }
            internal string? ElementDestinationType { get; set; }
            internal bool SourceIsArray { get; set; }

            /// <summary>The most objects one call of an object helper builds, itself included.</summary>
            internal int Builds { get; set; }

            /// <summary>Set when the source is a type an instance of a derived type can stand in for.</summary>
            internal bool SourceCanBeDerived { get; set; }
        }

        /// <summary>
        /// Helpers for one declared pair, named with that pair's prefix.
        /// </summary>
        /// <remarks>
        /// The prefix is per pair rather than per file because two declared pairs can each need a
        /// helper for a different type that happens to share a name, and a collision inside a
        /// generated file is a build break the consumer cannot fix. Sharing within a pair still
        /// happens: a Country reached through two paths is emitted once.
        /// </remarks>
        private sealed class PlanContext
        {
            private readonly Dictionary<string, Helper> _helpers = new(StringComparer.Ordinal);
            private readonly List<string> _open = new();
            private int _next;

            internal PlanContext(string prefix, bool counts)
            {
                Prefix = prefix;
                Counts = counts;
            }

            internal string Prefix { get; }

            /// <summary>Whether the referenced Mapsicle can count what the emitted code builds.</summary>
            internal bool Counts { get; }

            /// <summary>What a collection builds, and where a count of objects stops growing.</summary>
            internal const int Unbounded = int.MaxValue / 2;

            /// <summary>The most objects the members planned so far build.</summary>
            /// <remarks>
            /// By path and not by type: thirty types that each hold two of the next build a billion
            /// objects from thirty helpers.
            /// </remarks>
            internal int Built { get; set; }

            internal void Build(int objects) => Built = Math.Min(Built + objects, Unbounded);

            internal int NextTemp() => _next++;

            internal IEnumerable<Helper> Helpers => _helpers.Values;

            internal bool IsCyclic(string key) => _open.Contains(key);

            internal bool TryGetHelper(string key, out Helper helper) => _helpers.TryGetValue(key, out helper!);

            internal Helper Begin(string key, HelperKind kind, string sourceType, string destinationType)
            {
                var helper = new Helper($"{Prefix}{kind}{_next++}", kind, sourceType, destinationType);
                _helpers[key] = helper;
                _open.Add(key);
                return helper;
            }

            internal void End(string key) => _open.Remove(key);

            /// <summary>Marks a pair as being planned without giving it a helper of its own.</summary>
            /// <remarks>The declared pair is emitted as the root method, so it has no helper, but it
            /// still has to be on the stack or a member that re-enters it is not seen as a cycle.</remarks>
            internal void Open(string key) => _open.Add(key);

            internal void Close(string key) => _open.Remove(key);

            internal void Abandon(string key)
            {
                _helpers.Remove(key);
                _open.Remove(key);
            }
        }

        private sealed class MapPlan
        {
            internal MapPlan(
                INamedTypeSymbol source, INamedTypeSymbol destination,
                List<Assignment> assignments, List<Helper> helpers, string methodName, bool counts, int builds)
            {
                Source = source;
                Destination = destination;
                Assignments = assignments;
                Helpers = helpers;
                MethodName = methodName;
                Counts = counts;
                Builds = builds;
            }

            internal INamedTypeSymbol Source { get; }
            internal INamedTypeSymbol Destination { get; }
            internal List<Assignment> Assignments { get; }
            internal List<Helper> Helpers { get; }

            /// <summary>The static method both call sites invoke, so the body is written once.</summary>
            internal string MethodName { get; }

            /// <summary>What the extension calls: it holds a mapping call unless the pair can only build a few objects.</summary>
            internal string ExtensionCall =>
                HoldsCall ? $"{MethodName}Held(source)" : PassesCount ? $"{CountedName}(source, null)" : $"{MethodName}(source)";

            internal string HeldName => MethodName + "Held";

            /// <summary>The root's body, when it passes the count along to what it builds.</summary>
            internal string CountedName => MethodName + "Counted";

            internal bool PassesCount => Counts && BuildsMoreThanItsRoot;

            /// <remarks>
            /// A few objects leave nothing for the limit to bound, and holding a call added half
            /// again to the time of a two object map.
            /// </remarks>
            internal bool HoldsCall => Counts && Builds > FewObjects;

            private const int FewObjects = 16;

            /// <summary>The most objects a map of this pair builds inside its root.</summary>
            private int Builds { get; }

            internal bool BuildsMoreThanItsRoot => Helpers.Any(h => h.Kind != HelperKind.Enum);

            internal bool Counts { get; }
        }

        // ---- emitting -------------------------------------------------------------------------

        private static void Preamble(StringBuilder sb)
        {
            sb.AppendLine("// <auto-generated/>");
            sb.AppendLine("// Generated by Mapsicle.SourceGen. Do not edit.");
            sb.AppendLine("#nullable enable");
            sb.AppendLine();
            sb.AppendLine("// A member marked obsolete as a warning is still mapped, because the runtime engine maps it");
            sb.AppendLine("// and the two lanes have to agree, so the warning is suppressed here rather than handed to a");
            sb.AppendLine("// consumer who cannot edit this file. Obsolete as an ERROR is not listed, and cannot be: a");
            sb.AppendLine("// pragma disables warnings and CS0619 is an error. Those pairs are refused instead.");
            sb.AppendLine("#pragma warning disable CS0612, CS0618");
            sb.AppendLine();
            sb.AppendLine("// Nullable flow analysis cannot see that a helper only returns null when its argument was");
            sb.AppendLine("// null, so it warns on assignments that are already guarded. A consumer building with");
            sb.AppendLine("// TreatWarningsAsErrors would fail inside this file, which they did not write and cannot edit.");
            sb.AppendLine("#pragma warning disable CS8600, CS8601, CS8602, CS8603, CS8604, CS8619");
            sb.AppendLine();
        }

        /// <summary>
        /// Every emitted member name carries an <c>@</c>, including the ones that do not need it.
        /// </summary>
        /// <remarks>
        /// A member called <c>class</c> or <c>event</c> is legal C# written as <c>@class</c>, and a
        /// generator emitting the bare name produces source that does not compile. That is the worst
        /// failure available to a generator: the consumer's build breaks inside a file they did not
        /// write and cannot edit. Prefixing unconditionally is valid for ordinary identifiers too,
        /// so there is no keyword table to keep current.
        /// </remarks>
        private static string Emit(List<MapPlan> plans, bool needsModuleInitializer)
        {
            var sb = new StringBuilder();
            Preamble(sb);

            // netstandard2.0 and .NET Framework have no ModuleInitializerAttribute, and the file
            // referenced it anyway, so a project on either failed with CS0234. The compiler only
            // looks for the name, so declaring it here is enough, and every runtime runs a module
            // initializer. CS0436 is for a referenced assembly that exposes its own copy.
            if (needsModuleInitializer)
            {
                sb.AppendLine("#pragma warning disable CS0436");
                sb.AppendLine();
                sb.AppendLine("namespace System.Runtime.CompilerServices");
                sb.AppendLine("{");
                sb.AppendLine("    [global::System.AttributeUsage(global::System.AttributeTargets.Method, Inherited = false)]");
                sb.AppendLine("    internal sealed class ModuleInitializerAttribute : global::System.Attribute");
                sb.AppendLine("    {");
                sb.AppendLine("    }");
                sb.AppendLine("}");
                sb.AppendLine();
            }

            sb.AppendLine("namespace Mapsicle.Generated");
            sb.AppendLine("{");
            sb.AppendLine("    /// <summary>Compile-time mappers, registered into the engine at startup.</summary>");
            sb.AppendLine("    internal static class MapsicleGeneratedMappers");
            sb.AppendLine("    {");
            sb.AppendLine("        [global::System.Runtime.CompilerServices.ModuleInitializer]");
            sb.AppendLine("        internal static void Register()");
            sb.AppendLine("        {");

            foreach (var plan in plans)
            {
                var src = Full(plan.Source);
                var dst = Full(plan.Destination);

                // requiresDepthTracking is false and stays false: a pair whose graph contains a
                // cycle is refused at planning time, so nothing emitted here can recurse forever.
                sb.AppendLine($"            global::Mapsicle.Mapper.RegisterGenerated<{src}, {dst}>(");
                sb.AppendLine($"                {plan.MethodName},");
                sb.AppendLine("                requiresDepthTracking: false);");
                sb.AppendLine();
            }

            sb.AppendLine("        }");

            foreach (var plan in plans)
            {
                sb.AppendLine();
                if (plan.PassesCount) EmitRootDoors(sb, plan);

                EmitBody(
                    sb, plan.PassesCount ? plan.CountedName : plan.MethodName, Full(plan.Source), Full(plan.Destination),
                    plan.Assignments, nullable: false, parameters: plan.PassesCount ? CountParameter(plan) : "");

                foreach (var helper in plan.Helpers)
                {
                    sb.AppendLine();
                    EmitHelper(sb, helper, plan);
                }
            }

            sb.AppendLine("    }");
            sb.AppendLine("}");

            return sb.ToString();
        }

        // Null from the extension of a pair that holds no call.
        private static string CountParameter(MapPlan plan) => $", {Counter}{(plan.HoldsCall ? "" : "?")} count";

        /// <summary>
        /// The two ways into a root that builds more than itself: as the engine calls it, inside a
        /// call the engine opened, and as the extension calls it, opening one of its own so the
        /// limit applies there too.
        /// </summary>
        /// <remarks>
        /// The extension's is a method of its own because one holding a try is not inlined. In the
        /// extension it would keep the comparison of TDest from being folded at the call site. A
        /// pair that can only build a few objects has nothing to bound and is called directly.
        /// </remarks>
        private static void EmitRootDoors(StringBuilder sb, MapPlan plan)
        {
            var src = Full(plan.Source);
            var dst = Full(plan.Destination);
            sb.AppendLine($"        internal static {dst} {plan.MethodName}({src} source) => {plan.CountedName}(source, {Counter}.Current);");
            sb.AppendLine();
            if (!plan.HoldsCall) return;

            sb.AppendLine($"        private static class {plan.MethodName}Root");
            sb.AppendLine("        {");
            sb.AppendLine($"            internal static readonly bool Free = {Counter}.IsFreeRoot(typeof({src}));");
            sb.AppendLine("        }");
            sb.AppendLine();
            sb.AppendLine($"        internal static {dst} {plan.HeldName}({src} source)");
            sb.AppendLine("        {");
            sb.AppendLine($"            var count = {Counter}.Current;");
            sb.AppendLine($"            var opened = count.Open({plan.MethodName}Root.Free);");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine($"                return {plan.CountedName}(source, count);");
            sb.AppendLine("            }");
            sb.AppendLine("            finally");
            sb.AppendLine("            {");
            sb.AppendLine("                if (opened) count.Close();");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        private static void EmitBody(
            StringBuilder sb, string name, string sourceType, string destType,
            List<Assignment> assignments, bool nullable, bool guardRuntimeType = false, bool counts = false,
            string parameters = "", bool mayHoldNoCall = false)
        {
            var question = nullable ? "?" : "";
            sb.AppendLine($"        internal static {destType}{question} {name}({sourceType}{question} source{parameters})");
            sb.AppendLine("        {");
            if (nullable) sb.AppendLine("            if (source is null) return null;");

            // The members below were planned from the declared type. A member declared Animal and
            // holding a Dog came out with Breed empty, where the engine maps by the runtime type and
            // fills it. Anything that is not exactly the declared type goes to the engine.
            if (guardRuntimeType)
            {
                var uncounted = $"global::Mapsicle.Mapper.MapTo<{destType}>((object)source)";
                var derived = !counts ? uncounted : $"count.MapDerived<{destType}>(source, counted)";
                if (mayHoldNoCall) derived = $"count is null ? {uncounted} : {derived}";
                sb.AppendLine($"            if (source.GetType() != typeof({sourceType})) return {derived};");
            }

            if (counts) sb.AppendLine(mayHoldNoCall ? "            count?.Add(1);" : "            if (!counted) count.Add(1);");

            sb.AppendLine($"            return new {destType}");
            sb.AppendLine("            {");

            for (var i = 0; i < assignments.Count; i++)
            {
                var comma = i == assignments.Count - 1 ? "" : ",";
                sb.AppendLine($"                @{assignments[i].DestinationName} = {assignments[i].Expression}{comma}");
            }

            sb.AppendLine("            };");
            sb.AppendLine("        }");
        }

        /// <summary>
        /// A collection helper, keeping the concrete type and indexing it.
        /// </summary>
        /// <remarks>
        /// The parameter is <c>List&lt;T&gt;</c> or <c>T[]</c>, never an interface. Widening it makes
        /// foreach call <c>IEnumerable&lt;T&gt;.GetEnumerator()</c>, which boxes the struct
        /// enumerator on the heap and dispatches every MoveNext and Current through an interface.
        /// Measured on four collections holding five items, that costs 38.5 ns and 120 bytes against
        /// the indexed form, and it is the entire gap between the nearest competitor and hand
        /// written code. The destination is pre-sized for the same reason.
        /// </remarks>
        private static void EmitHelper(StringBuilder sb, Helper helper, MapPlan plan)
        {
            var counts = plan.Counts;
            if (helper.Kind == HelperKind.Enum)
            {
                EmitEnumSwitch(sb, helper);
                return;
            }

            if (helper.Kind == HelperKind.Object)
            {
                EmitBody(
                    sb, helper.Name, helper.SourceType, helper.DestinationType, helper.Assignments,
                    nullable: true, guardRuntimeType: helper.SourceCanBeDerived, counts: counts,
                    parameters: counts ? CountParameter(plan) + ", bool counted" : "", mayHoldNoCall: counts && !plan.HoldsCall);
                return;
            }

            var element = helper.ElementSourceType!;
            var destElement = helper.ElementDestinationType!;
            var parameter = helper.SourceIsArray ? $"{element}[]" : $"global::System.Collections.Generic.List<{element}>";
            var count = helper.SourceIsArray ? "Length" : "Count";

            sb.AppendLine($"        internal static global::System.Collections.Generic.List<{destElement}>? {helper.Name}({parameter}? source{(counts ? CountParameter(plan) : "")})");
            sb.AppendLine("        {");
            // Null, not an empty list. The engine reaches a collection member through the nested map
            // call, which returns null for a null source, so returning an empty list made the two
            // lanes disagree on a shape that is ordinary in data loaded from a database.
            sb.AppendLine($"            if (source is null) return null;");
            sb.AppendLine();
            // Before the list is allocated, so one too large for the limit is refused and not sized.
            if (counts) sb.AppendLine($"            count.Add(source.{count});");
            sb.AppendLine($"            var target = new global::System.Collections.Generic.List<{destElement}>(source.{count});");
            sb.AppendLine($"            for (var i = 0; i < source.{count}; i++)");
            sb.AppendLine("            {");
            sb.AppendLine($"                var item = source[i];");
            sb.AppendLine($"                target.Add({helper.ElementExpression});");
            sb.AppendLine("            }");
            sb.AppendLine();
            sb.AppendLine("            return target;");
            sb.AppendLine("        }");
        }

        /// <summary>The enum switch, with every arm resolved while the file was generated.</summary>
        private static void EmitEnumSwitch(StringBuilder sb, Helper helper)
        {
            sb.AppendLine($"        internal static {helper.DestinationType} {helper.Name}({helper.SourceType} value)");
            sb.AppendLine("        {");
            sb.AppendLine("            switch (value)");
            sb.AppendLine("            {");

            foreach (var arm in helper.Assignments)
            {
                var result = arm.DestinationName is null
                    ? $"default({helper.DestinationType})"
                    : $"{helper.DestinationType}.@{arm.DestinationName}";
                sb.AppendLine($"                case {helper.SourceType}.@{arm.SourceName}: return {result};");
            }

            // An undefined value passes through as its number, as the engine does, unless the
            // destination's underlying type cannot hold it.
            sb.AppendLine($"                default: return {helper.PassThrough ?? $"default({helper.DestinationType})"};");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
        }

        /// <summary>
        /// Emits a <c>MapTo</c> extension per declared source type, so a declared pair skips the lookup.
        /// </summary>
        /// <remarks>
        /// Registering a generated mapper removes the compile, not the route to it. Measured on an
        /// idle machine, the same five member copy costs 12.3 ns reached through the typed overload
        /// and 28.0 ns reached through <c>MapTo&lt;TDest&gt;(object)</c>, because that route pays a
        /// GetType, a tuple key, a dictionary probe for the delegate, a second probe to decide on
        /// depth tracking, a delegate cast and an invoke. Hand written is 9.5 ns, and this extension
        /// is 10.2.
        ///
        /// An extension whose receiver is the declared source type is more specific than the one
        /// taking <c>object</c>, so the compiler binds to it and the pair is resolved when you
        /// compile rather than when you run. The destination is still a type argument, so it is
        /// checked here, which is a type handle comparison rather than a hash lookup. Anything this
        /// method was not generated for falls through to the engine unchanged.
        ///
        /// It is emitted into the source type's own namespace, which is the only placement that
        /// reliably wins. C# searches enclosing namespaces from the innermost outward and stops at
        /// the first one holding an applicable candidate. Putting it in the global namespace failed
        /// exactly that way: a call site inside <c>Mapsicle.SourceGen.Tests</c> has <c>Mapsicle</c>
        /// as an ancestor namespace, so the search found <c>Mapper.MapTo(object)</c> there and never
        /// reached the global namespace. It bound in a benchmark whose types happened to sit in the
        /// global namespace, and a timing that improved was the only evidence either way, which is
        /// the worst outcome available here: no error, no speedup, and a number that says it worked.
        /// </remarks>
        private static string EmitExtensions(List<MapPlan> plans)
        {
            var sb = new StringBuilder();
            Preamble(sb);

            var byNamespace = plans.GroupBy(p => p.Source.ContainingNamespace.IsGlobalNamespace
                ? ""
                : p.Source.ContainingNamespace.ToDisplayString());

            foreach (var namespaceGroup in byNamespace)
            {
                var indent = "";
                if (namespaceGroup.Key.Length > 0)
                {
                    sb.AppendLine($"namespace {namespaceGroup.Key}");
                    sb.AppendLine("{");
                    indent = "    ";
                }

                sb.AppendLine($"{indent}/// <summary>Compile-time bound MapTo for the pairs this assembly declared.</summary>");
                sb.AppendLine($"{indent}internal static class MapsicleGeneratedExtensions");
                sb.AppendLine($"{indent}{{");
                EmitGroup(sb, namespaceGroup, indent);
                sb.AppendLine($"{indent}}}");

                if (namespaceGroup.Key.Length > 0) sb.AppendLine("}");
                sb.AppendLine();
            }

            return sb.ToString();
        }

        private static void EmitGroup(StringBuilder sb, IEnumerable<MapPlan> plans, string indent)
        {
            var bySource = plans.GroupBy(p => Full(p.Source)).ToList();

            foreach (var group in bySource)
            {
                var src = group.Key;
                sb.AppendLine($"{indent}    /// <summary>Maps a <see cref=\"{Escape(src)}\"/> into <typeparamref name=\"TDest\"/>.</summary>");
                // A struct receiver is not nullable here. Emitting "this S? source" and then handing
                // it to a body that takes S is CS1503 in the consumer's build, inside a file they
                // did not write. A struct cannot be null, so the guard goes with the question mark.
                var isValueType = group.First().Source.IsValueType;

                sb.AppendLine($"{indent}    public static TDest? MapTo<TDest>(this {src}{(isValueType ? "" : "?")} source)");
                sb.AppendLine($"{indent}    {{");
                if (!isValueType) sb.AppendLine($"{indent}        if (source is null) return default;");

                // A derived instance behind a variable of the declared type bound here and was
                // mapped as the declared type, so a member only the derived type has stayed at its
                // default. The same call without the generator maps by the runtime type.
                if (CanBeDerived(group.First().Source))
                {
                    sb.AppendLine($"{indent}        if (source.GetType() != typeof({src})) return global::Mapsicle.Mapper.MapTo<TDest>((object)source);");
                }

                sb.AppendLine();

                foreach (var plan in group)
                {
                    var dst = Full(plan.Destination);

                    // One static call, not a copy of the body. The body lives in one place so the
                    // registered delegate and this call site cannot drift, and the JIT inlines it.
                    sb.AppendLine($"{indent}        if (typeof(TDest) == typeof({dst}))");
                    sb.AppendLine($"{indent}        {{");
                    sb.AppendLine($"{indent}            return (TDest)(object)global::Mapsicle.Generated.MapsicleGeneratedMappers.{plan.ExtensionCall};");
                    sb.AppendLine($"{indent}        }}");
                    sb.AppendLine();
                }

                sb.AppendLine($"{indent}        // Not a pair this assembly declared, so the engine resolves it as before.");
                sb.AppendLine($"{indent}        return global::Mapsicle.Mapper.MapTo<TDest>((object)source);");
                sb.AppendLine($"{indent}    }}");
                sb.AppendLine();
            }
        }

        private static string Escape(string value) => value.Replace("<", "{").Replace(">", "}");
    }
}
