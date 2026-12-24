namespace AutoMapper.IntegrationTests;

public abstract class IntegrationTest<TInitializer> : AutoMapperSpecBase, IAsyncLifetime where TInitializer : IInitializer, new()
{
    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
    Task IAsyncLifetime.InitializeAsync() => new TInitializer().Migrate();
}
public interface IInitializer
{
    Task Migrate();
}
public class DropCreateDatabaseAlways<TContext> : IInitializer where TContext : DbContext, new()
{
    protected virtual void Seed(TContext context){}
    public async Task Migrate()
    {
        InMemoryDatabase.Reset(typeof(TContext));
        await using var context = new TContext();
        var database = context.Database;
        var strategy = database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () => await database.EnsureCreatedAsync());

        Seed(context);

        await context.SaveChangesAsync();
    }
}
public abstract class LocalDbContext : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseSqlite(InMemoryDatabase.ConnectionString(GetType()))
            .ReplaceService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper, BracketIdentifiers>();
}
// Seven tests read the SQL text and look for [Name], as SQL Server writes it. SQLite accepts the same quoting.
class BracketIdentifiers(Microsoft.EntityFrameworkCore.Storage.RelationalSqlGenerationHelperDependencies dependencies)
    : Microsoft.EntityFrameworkCore.Sqlite.Storage.Internal.SqliteSqlGenerationHelper(dependencies)
{
    public override string EscapeIdentifier(string identifier) => identifier.Replace("]", "]]");
    public override void EscapeIdentifier(System.Text.StringBuilder builder, string identifier) => builder.Append(EscapeIdentifier(identifier));
    public override string DelimitIdentifier(string identifier) => $"[{EscapeIdentifier(identifier)}]";
    public override void DelimitIdentifier(System.Text.StringBuilder builder, string identifier) => builder.Append(DelimitIdentifier(identifier));
    public override string DelimitIdentifier(string name, string schema) => DelimitIdentifier(name);
    public override void DelimitIdentifier(System.Text.StringBuilder builder, string name, string schema) => DelimitIdentifier(builder, name);
}
static class InMemoryDatabase
{
    // A shared in-memory database lives as long as one connection to it is open, so one is held per context type.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Microsoft.Data.Sqlite.SqliteConnection> Open = new();
    public static string ConnectionString(Type context) => Open.GetOrAdd(context, _ => Create()).ConnectionString;
    public static void Reset(Type context) => Open[context] = Create();
    static Microsoft.Data.Sqlite.SqliteConnection Create()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared");
        connection.Open();
        return connection;
    }
}
