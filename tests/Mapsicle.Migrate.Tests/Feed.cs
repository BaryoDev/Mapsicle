namespace Mapsicle.Migrate.Tests;

/// <summary>
/// A folder feed with the drop-in packed from this repository, and a stand-in for it that has just
/// enough of the AutoMapper names for the sample to compile and maps wrongly on purpose.
/// </summary>
public sealed class Feed : IAsyncLifetime
{
    public const string Working = "0.0.1-local";
    public const string Wrong = "0.0.2-wrong";

    private readonly string _work = Directory.CreateTempSubdirectory("migrate-feed-src-").FullName;

    public string Folder { get; } = Directory.CreateTempSubdirectory("migrate-feed-").FullName;

    /// <summary>Keeps the stand-ins out of the machine's own package folder, which every other build reads.</summary>
    public string PackagesFolder { get; } = Directory.CreateTempSubdirectory("migrate-feed-packages-").FullName;

    public async Task InitializeAsync()
    {
        File.WriteAllText(Path.Combine(_work, "StandIn.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
                <PackageId>{Destinations.DropInPackage}</PackageId>
                <AssemblyName>{Destinations.DropInAssembly}</AssemblyName>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_work, "StandIn.cs"), """
            namespace AutoMapper
            {
                public interface IMapper { TDestination Map<TDestination>(object source); }
                public interface IMapperConfigurationExpression { void CreateMap<TSource, TDestination>(); }
                public class MapperConfiguration : IMapperConfigurationExpression, IMapper
                {
                    public MapperConfiguration(System.Action<IMapperConfigurationExpression> configure) => configure(this);
                    public void CreateMap<TSource, TDestination>() { }
                    public IMapper CreateMapper() => this;
                    public TDestination Map<TDestination>(object source)
                    {
                        var result = System.Activator.CreateInstance<TDestination>();
                        foreach (var property in typeof(TDestination).GetProperties())
                        {
                            if (property.PropertyType == typeof(string)) continue;
                            property.SetValue(result, source.GetType().GetProperty(property.Name)!.GetValue(source));
                        }
                        return result;
                    }
                }
            }
            """);
        await PackAsync(_work, Wrong);
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repository.FullName, "Mapsicle.sln")))
            repository = repository.Parent ?? throw new InvalidOperationException("Mapsicle.sln was not found above the tests");
        foreach (var project in new[] { "Mapsicle", Destinations.DropInPackage })
            await PackAsync(Path.Combine(repository.FullName, "src", project), Working);
    }

    // The artifacts path keeps this build out of the repository's own obj folders.
    private async Task PackAsync(string project, string version)
    {
        var result = await ProcessRunner.RunAsync("dotnet",
            ["pack", project, "-c", "Release", "-o", Folder, $"-p:Version={version}", "--artifacts-path", Path.Combine(_work, "artifacts"), "--nologo"], _work);
        Assert.True(result.ExitCode == 0, result.Output);
    }

    public Task DisposeAsync()
    {
        foreach (var folder in new[] { _work, Folder, PackagesFolder })
            Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }
}
