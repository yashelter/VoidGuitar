using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VoidGuitar.Storage.Repositories;

namespace VoidGuitar.Storage.Tests;

internal sealed class SqliteInMemoryTestFixture : IAsyncDisposable
{
    public SqliteConnection Connection { get; }

    public SqliteInMemoryTestFixture()
    {
        Connection = new SqliteConnection("Data Source=:memory:");
        Connection.Open();
    }

    public VoidGuitarDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<VoidGuitarDbContext>()
            .UseSqlite(Connection)
            .Options;

        return new VoidGuitarDbContext(options);
    }

    public async Task<VoidGuitarDbContext> CreateInitializedDbContextAsync()
    {
        var context = CreateDbContext();
        var initializer = new DatabaseInitializer(context);
        await initializer.EnsureInitializedAsync();
        return context;
    }

    public ServiceProvider BuildServiceProvider()
    {
        var services = new ServiceCollection();
        services.AddVoidGuitarStorage(options => options.UseSqlite(Connection));
        return services.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync();
    }
}
