using DfE.GIAP.Core.Common;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Core.UnitTests.Common.Infrastructure.Postgres;

public sealed class AddGiapDbContextTests
{
    private const string ConnectionString = "Host=localhost;Database=giap";

    [Fact]
    public async Task ACommandTimeout_AppliesToTheContextsFromTheFactory_AndTheScopedContext()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddGiapDbContext(ConnectionString, commandTimeout: TimeSpan.FromHours(1))
            .BuildServiceProvider();

        // The ingest writers create their contexts from the factory
        await using GiapDbContext fromFactory = await provider.GetRequiredService<IDbContextFactory<GiapDbContext>>().CreateDbContextAsync();
        using IServiceScope scope = provider.CreateScope();

        Assert.Equal(3600, fromFactory.Database.GetCommandTimeout());
        Assert.Equal(3600, scope.ServiceProvider.GetRequiredService<GiapDbContext>().Database.GetCommandTimeout());
    }

    [Fact]
    public async Task NoCommandTimeout_LeavesNpgsqlsDefault()
    {
        using ServiceProvider provider = new ServiceCollection()
            .AddGiapDbContext(ConnectionString)
            .BuildServiceProvider();

        await using GiapDbContext dbContext = await provider.GetRequiredService<IDbContextFactory<GiapDbContext>>().CreateDbContextAsync();

        Assert.Null(dbContext.Database.GetCommandTimeout());
    }
}
