using DfE.GIAP.Core.Downloads;
using DfE.GIAP.Core.Downloads.Application.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Core.UnitTests.Downloads;

public sealed class CompositionRootDataSourceTests
{
    [Fact]
    public void AddDownloadDependencies_UsesCosmosDb_ByDefault()
    {
        Assert.Equal(
            [
                typeof(CosmosDbNationalPupilReadOnlyRepository),
                typeof(CosmosDbPupilPremiumReadOnlyRepository),
                typeof(CosmosDbFurtherEducationReadOnlyRepository)
            ],
            RegisteredRepositories(dataSource: null));
    }

    [Fact]
    public void AddDownloadDependencies_UsesCosmosDb_WhenConfigured()
    {
        Assert.Equal(typeof(CosmosDbNationalPupilReadOnlyRepository), RegisteredRepositories("CosmosDb")[0]);
    }

    [Fact]
    public void AddDownloadDependencies_UsesPostgres_WhenConfigured()
    {
        Assert.Equal(
            [
                typeof(PostgresNationalPupilReadOnlyRepository),
                typeof(PostgresPupilPremiumReadOnlyRepository),
                typeof(PostgresFurtherEducationReadOnlyRepository)
            ],
            RegisteredRepositories("postgres"));
    }

    [Fact]
    public void AddDownloadDependencies_Throws_ForAnUnknownDataSource()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => RegisteredRepositories("AzureSearch"));
    }

    private static Type?[] RegisteredRepositories(string? dataSource)
    {
        Dictionary<string, string?> settings = [];
        if (dataSource is not null)
        {
            settings["DataSources:PupilData"] = dataSource;
        }

        ServiceCollection services = new();
        services.AddDownloadDependencies(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        Type[] repositoryTypes =
        [
            typeof(INationalPupilReadOnlyRepository),
            typeof(IPupilPremiumReadOnlyRepository),
            typeof(IFurtherEducationReadOnlyRepository)
        ];

        return [.. repositoryTypes.Select(type => services.Single(descriptor => descriptor.ServiceType == type).ImplementationType)];
    }
}
