using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByUniqueLearnerNumber;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.Models;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByUniquePupilNumber;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByUniquePupilNumber;
using DfE.GIAP.Core.Search.Infrastructure.Postgres;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Core.Search.Extensions;

internal static class PostgresSearchCompositionRootExtensions
{
    public static IServiceCollection AddPostgresSearch(this IServiceCollection services)
    {
        services
            .AddScoped<ILearnerSearchQuery<NationalPupilDatabaseLearners>, NationalPupilDatabaseSearchQuery>()
            .AddScoped<ILearnerSearchQuery<PupilPremiumLearners>, PupilPremiumSearchQuery>()
            .AddScoped<ILearnerSearchQuery<FurtherEducationLearners>, FurtherEducationSearchQuery>();

        services
            .AddScoped<
                IUseCase<NationalPupilDatabaseSearchByNameRequest, SearchResponse<NationalPupilDatabaseLearners>>,
                PostgresNationalPupilDatabaseSearchByNameUseCase>()
            .AddScoped<
                IUseCase<NationalPupilDatabaseSearchByUniquePupilNumberRequest, SearchResponse<NationalPupilDatabaseLearners>>,
                PostgresNationalPupilDatabaseSearchByUniquePupilNumberUseCase>()
            .AddScoped<
                IUseCase<PupilPremiumSearchByNameRequest, SearchResponse<PupilPremiumLearners>>,
                PostgresPupilPremiumSearchByNameUseCase>()
            .AddScoped<
                IUseCase<PupilPremiumSearchByUniquePupilNumberRequest, SearchResponse<PupilPremiumLearners>>,
                PostgresPupilPremiumSearchByUniquePupilNumberUseCase>()
            .AddScoped<
                IUseCase<FurtherEducationSearchByNameRequest, SearchResponse<FurtherEducationLearners>>,
                PostgresFurtherEducationSearchByNameUseCase>()
            .AddScoped<
                IUseCase<FurtherEducationSearchByUniqueLearnerNumberRequest, SearchResponse<FurtherEducationLearners>>,
                PostgresFurtherEducationSearchByUniqueLearnerNumberUseCase>();

        return services;
    }
}
