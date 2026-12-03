using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByName;

internal sealed class PostgresPupilPremiumSearchByNameUseCase : IUseCase<PupilPremiumSearchByNameRequest, SearchResponse<PupilPremiumLearners>>
{
    private readonly ILearnerSearchQuery<PupilPremiumLearners> _query;

    public PostgresPupilPremiumSearchByNameUseCase(ILearnerSearchQuery<PupilPremiumLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<PupilPremiumLearners>> HandleRequestAsync(PupilPremiumSearchByNameRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerNameSearch? search = SearchRequestTranslator.ToNameSearch(
            request.SearchKeywords, request.SearchCriteria, request.SortOrder, request.FilterRequests, request.Offset);

        if (search is null)
        {
            return SearchResponse<PupilPremiumLearners>.Create(PupilPremiumLearners.CreateEmpty(), totalResults: 0);
        }

        LearnerNameSearchResult<PupilPremiumLearners> result = await _query.SearchByNameAsync(search);

        return SearchResponse<PupilPremiumLearners>.Create(
            result.Learners,
            SearchRequestTranslator.ToSearchFacets(result.Facets, request.SearchCriteria!.Facets),
            result.Learners.Count);
    }
}
