using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByName;

internal sealed class PostgresNationalPupilDatabaseSearchByNameUseCase : IUseCase<NationalPupilDatabaseSearchByNameRequest, SearchResponse<NationalPupilDatabaseLearners>>
{
    private readonly ILearnerSearchQuery<NationalPupilDatabaseLearners> _query;

    public PostgresNationalPupilDatabaseSearchByNameUseCase(ILearnerSearchQuery<NationalPupilDatabaseLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<NationalPupilDatabaseLearners>> HandleRequestAsync(NationalPupilDatabaseSearchByNameRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerNameSearch? search = SearchRequestTranslator.ToNameSearch(
            request.SearchKeywords, request.SearchCriteria, request.SortOrder, request.FilterRequests, request.Offset);

        if (search is null)
        {
            return SearchResponse<NationalPupilDatabaseLearners>.Create(NationalPupilDatabaseLearners.CreateEmpty(), totalResults: 0);
        }

        LearnerNameSearchResult<NationalPupilDatabaseLearners> result = await _query.SearchByNameAsync(search);

        return SearchResponse<NationalPupilDatabaseLearners>.Create(
            result.Learners,
            SearchRequestTranslator.ToSearchFacets(result.Facets, request.SearchCriteria!.Facets),
            result.Learners.Count);
    }
}
