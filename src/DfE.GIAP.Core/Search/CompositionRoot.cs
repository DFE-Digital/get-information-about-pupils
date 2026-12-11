using Dfe.Data.Common.Infrastructure.CognitiveSearch;
using Dfe.Data.Common.Infrastructure.CognitiveSearch.Filtering.FilterExpressions;
using Dfe.Data.Common.Infrastructure.CognitiveSearch.Filtering.FilterExpressions.Factories;
using DfE.GIAP.Core.Common.DataSources;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Options.Search;
using DfE.GIAP.Core.Search.Extensions;
using DfE.GIAP.Core.Search.Infrastructure.Shared.Builders;
using DfE.GIAP.Core.Search.Infrastructure.Shared.Mappers;
using DfE.GIAP.Core.Search.Infrastructure.Shared.SearchFilterExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using AzureFacetResult = Azure.Search.Documents.Models.FacetResult;

namespace DfE.GIAP.Core.Search;

public static class CompositionRoot
{
    /// <summary>
    /// Registers the search use cases, backed by Azure Search or Postgres as <c>DataSources:Search</c> says.
    /// Postgres needs the <c>GiapDbContext</c> registered too.
    /// </summary>
    public static IServiceCollection AddSearchCore(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        // The web app builds requests from the index options whichever source answers them.
        services
            .AddSearchOptions(configuration);

        services.AddSingleton<IMapper<SearchCriteriaOptions, SearchCriteria>, SearchCriteriaOptionsToSearchCriteriaMapper>();

        return DataSourcesOptions.FromConfiguration(configuration).Search switch
        {
            SearchDataSource.AzureSearch => services.AddAzureSearch(configuration),
            SearchDataSource.Postgres => services.AddPostgresSearch(),
            SearchDataSource source => throw new InvalidOperationException($"Unknown search data source '{source}'.")
        };
    }

    private static IServiceCollection AddAzureSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddTransient<ISearchOptionsBuilder, SearchOptionsBuilder>();

        // Register shared cognitive search and filter services.
        services.AddAzureSearchServices(configuration);
        services.AddAzureIndexNamesConfigurationProvider(configuration);
        services.AddAzureSearchFilterServices(configuration);

        services
            .AddNationalPupilDatabaseSearchByName()
            .AddNationalPupilDatabaseSearchByUpn()
            .AddPupilPremiumSearchByName()
            .AddPupilPremiumSearchByUpn()
            .AddFurtherEducationSearchByName()
            .AddFurtherEducationSearchByUniqueLearnerNumber()
            .AddFilterExpressions()
            .AddSingleton<
                IMapper<
                    Dictionary<string, IList<AzureFacetResult>>, SearchFacets>,
                    AzureSearchFacetResultsToEstablishmentFacetsMapper>();

        return services;
    }

    private static IServiceCollection AddFilterExpressions(this IServiceCollection services)
    {
        services
            .AddScoped<SearchCollectionValuedFilterExpression>()
            .AddScoped<SearchByEqualityFilterExpression>();

        services.AddSingleton<ISearchFilterExpressionFactory>(provider =>
        {
            IServiceScope scopedSearchFilterExpressionProvider = provider.CreateScope();
            Dictionary<string, Func<ISearchFilterExpression>> searchFilterExpressions =
                new()
                {
                    ["SearchInFilterExpression"] = () =>
                        scopedSearchFilterExpressionProvider
                            .ServiceProvider.GetRequiredService<SearchInFilterExpression>(),
                    ["LessThanOrEqualToExpression"] = () =>
                        scopedSearchFilterExpressionProvider
                            .ServiceProvider.GetRequiredService<LessThanOrEqualToExpression>(),
                    ["SearchCollectionValuedFilterExpression"] = () =>
                        scopedSearchFilterExpressionProvider.
                            ServiceProvider.GetRequiredService<SearchCollectionValuedFilterExpression>(),
                    ["SearchByEqualityFilterExpression"] = () =>
                        scopedSearchFilterExpressionProvider
                            .ServiceProvider.GetRequiredService<SearchByEqualityFilterExpression>()
                };

            return new SearchFilterExpressionFactory(searchFilterExpressions);
        });
        return services;
    }
}
