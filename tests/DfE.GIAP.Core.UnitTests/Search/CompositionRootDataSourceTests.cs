using DfE.GIAP.Core.Search;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByUniqueLearnerNumber;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.Models;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByUniquePupilNumber;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByUniquePupilNumber;
using DfE.GIAP.SharedTests.Runtime.TestDoubles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Core.UnitTests.Search;

public sealed class CompositionRootDataSourceTests
{
    [Fact]
    public void AddSearchCore_UsesAzureSearch_ByDefault()
    {
        Assert.Equal(
            [
                typeof(NationalPupilDatabaseSearchByNameUseCase),
                typeof(NationalPupilDatabaseSearchByUniquePupilNumberUseCase),
                typeof(PupilPremiumSearchByNameUseCase),
                typeof(PupilPremiumSearchByUniquePupilNumberUseCase),
                typeof(FurtherEducationSearchByNameUseCase),
                typeof(FurtherEducationSearchByUniqueLearnerNumberUseCase)
            ],
            RegisteredUseCases(dataSource: null));
    }

    [Fact]
    public void AddSearchCore_UsesAzureSearch_WhenConfigured()
    {
        Assert.Equal(typeof(NationalPupilDatabaseSearchByNameUseCase), RegisteredUseCases("AzureSearch")[0]);
    }

    [Fact]
    public void AddSearchCore_UsesPostgres_WhenConfigured()
    {
        Assert.Equal(
            [
                typeof(PostgresNationalPupilDatabaseSearchByNameUseCase),
                typeof(PostgresNationalPupilDatabaseSearchByUniquePupilNumberUseCase),
                typeof(PostgresPupilPremiumSearchByNameUseCase),
                typeof(PostgresPupilPremiumSearchByUniquePupilNumberUseCase),
                typeof(PostgresFurtherEducationSearchByNameUseCase),
                typeof(PostgresFurtherEducationSearchByUniqueLearnerNumberUseCase)
            ],
            RegisteredUseCases("postgres"));
    }

    [Fact]
    public void AddSearchCore_Throws_ForAnUnknownDataSource()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => RegisteredUseCases("Cosmos"));
    }

    private static Type?[] RegisteredUseCases(string? dataSource)
    {
        IConfigurationBuilder builder = ConfigurationTestDoubles.DefaultConfigurationBuilder()
            .WithAzureSearchConnectionOptions()
            .WithSearchOptions();

        if (dataSource is not null)
        {
            builder.AddInMemoryCollection(new Dictionary<string, string?> { ["DataSources:Search"] = dataSource });
        }

        ServiceCollection services = new();
        services.AddSearchCore(builder.Build());

        Type[] useCaseTypes =
        [
            typeof(IUseCase<NationalPupilDatabaseSearchByNameRequest, SearchResponse<NationalPupilDatabaseLearners>>),
            typeof(IUseCase<NationalPupilDatabaseSearchByUniquePupilNumberRequest, SearchResponse<NationalPupilDatabaseLearners>>),
            typeof(IUseCase<PupilPremiumSearchByNameRequest, SearchResponse<PupilPremiumLearners>>),
            typeof(IUseCase<PupilPremiumSearchByUniquePupilNumberRequest, SearchResponse<PupilPremiumLearners>>),
            typeof(IUseCase<FurtherEducationSearchByNameRequest, SearchResponse<FurtherEducationLearners>>),
            typeof(IUseCase<FurtherEducationSearchByUniqueLearnerNumberRequest, SearchResponse<FurtherEducationLearners>>)
        ];

        return [.. useCaseTypes.Select(type => services.Single(descriptor => descriptor.ServiceType == type).ImplementationType)];
    }
}
