using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Puts MassTransit back on version 8, which is Apache-2.0 and still receives releases.
/// docs/moving-off-paid-libraries.md has the reasons.
/// </summary>
internal sealed class MassTransitMove : LibraryMove
{
    public const string FreeVersion = "8.5.13";

    /// <summary>The packages published at <see cref="FreeVersion"/>. Another MassTransit package has no free version to go to.</summary>
    private static readonly string[] Packages =
    [
        "MassTransit", "MassTransit.Abstractions", "MassTransit.ActiveMQ", "MassTransit.AmazonS3", "MassTransit.AmazonSQS",
        "MassTransit.Analyzers", "MassTransit.Azure.Cosmos", "MassTransit.Azure.Cosmos.Table", "MassTransit.Azure.ServiceBus.Core", "MassTransit.Azure.Storage",
        "MassTransit.DapperIntegration", "MassTransit.DynamoDb", "MassTransit.EntityFramework", "MassTransit.EntityFrameworkCore",
        "MassTransit.EventHub", "MassTransit.Hangfire", "MassTransit.Interop.NServiceBus", "MassTransit.Kafka", "MassTransit.Marten",
        "MassTransit.MessagePack", "MassTransit.MongoDb", "MassTransit.Newtonsoft", "MassTransit.NHibernate", "MassTransit.Quartz",
        "MassTransit.RabbitMQ", "MassTransit.Redis", "MassTransit.SignalR", "MassTransit.SqlTransport.PostgreSQL",
        "MassTransit.SqlTransport.SqlServer", "MassTransit.StateMachineVisualizer", "MassTransit.TestFramework",
        "MassTransit.WebJobs.EventHubs", "MassTransit.WebJobs.ServiceBus",
    ];

    /// <summary>Packages that keep state in a database, whose layout may differ between the two versions.</summary>
    private static readonly HashSet<string> Stores = new(StringComparer.OrdinalIgnoreCase)
    {
        "MassTransit.Azure.Cosmos", "MassTransit.Azure.Cosmos.Table", "MassTransit.DapperIntegration", "MassTransit.DynamoDb", "MassTransit.EntityFramework",
        "MassTransit.EntityFrameworkCore", "MassTransit.Marten", "MassTransit.MongoDb", "MassTransit.NHibernate", "MassTransit.Redis",
        "MassTransit.SqlTransport.PostgreSQL", "MassTransit.SqlTransport.SqlServer",
    };

    /// <summary>
    /// Names a caller writes that version 9 has and <see cref="FreeVersion"/> does not, from comparing
    /// the public members of the two packages. Names other libraries use as well are left out: the
    /// compiler reports those.
    /// </summary>
    private static readonly string[] OnlyInVersion9 =
    [
        "AddMessageRoute", "RegisterMessageRoute", "ConfigureMessageRoute", "IConfigureMessageRoute", "IncludeMessageRoutes",
        "EnableBusOutbox", "DisableBusOutbox", "BusOutboxMode", "SkipOutbox", "SkipOutboxAttribute", "ITransactionalOutbox",
        "EnableMessageArchive", "SqlMessageArchiveOptions", "ConfigureDeliveryRetry", "GetDeliveryRetryCount",
        "IBusMetadataExplorer", "AddBusMetadataExplorer", "GetBusTestHarness", "SetInstanceConcurrentJobLimit", "TestContextSaveMode",
        "SetTestContextSaveMode", "GetScopedClientFactory", "OutboxRetryOptions", "MessageRouteAddressProvider",
    ];

    private static readonly LicenceCalls Licence = new("MassTransit", ["SetLicense"], file =>
        file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => SourceEdit.CalledName(i) is "SetLicense" or "SetLicenseLocation")
            .Where(i => i.Expression is MemberAccessExpressionSyntax));

    public override string Name => "masstransit";
    protected override string Library => "MassTransit";

    protected override PackageMap CreateMap(MoveContext context)
    {
        // The ones without a free version are in the map so that they are found, and are then refused.
        var found = context.Workspace.Files.SelectMany(f => f.PackageItems()).SelectMany(i => i.Ids).Where(id => Unpublished(id));
        return new PackageMap(Library, Packages.Concat(found).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(id => new KeyValuePair<string, PackageTarget?>(id, new PackageTarget(id, FreeVersion))), IsCharged);
    }

    private static bool Unpublished(string id)
        => id.StartsWith("MassTransit.", StringComparison.OrdinalIgnoreCase) && !Packages.Contains(id, StringComparer.OrdinalIgnoreCase);

    private static bool IsCharged(Version version) => version.Major >= 9;

    protected override string? LeftAlone(string id, Version? version)
        => version is not null && !IsCharged(version) ? "this version is Apache-2.0 and free, so it does not have to move" : null;

    protected override bool Obstructs(string id, Version? minimum) => minimum is not null && IsCharged(minimum);

    protected override IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        foreach (var item in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include"))
        {
            foreach (var id in item.Ids.Where(Unpublished))
            {
                if (LowestVersion(context, project, id) is { } version && IsCharged(version))
                    yield return $"{id} was not published at {FreeVersion}, so there is no free version of it to go to";
            }
        }
        foreach (var blocker in Licence.Blockers(context, project))
            yield return blocker;
        var sites = NewMembers.Find(context, project, OnlyInVersion9, _ => true).ToList();
        if (sites.Count > 0)
            yield return $"it uses members that MassTransit {FreeVersion} does not have: {Sites(sites)}";
    }

    protected override void MoveSources(MoveContext context, IReadOnlySet<Project> moving)
    {
        Licence.Remove(context, moving);
        foreach (var project in moving)
        {
            foreach (var id in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion).SelectMany(i => i.Ids).Where(Stores.Contains).Distinct())
                context.Report.Add(Library, FindingKind.Note, project.Name, $"{id} keeps state in a database. If version 9 has already changed that database, version {FreeVersion} may not read it, and tests against an empty one will not show it. Check a copy of the real data first.");
        }
    }
}
