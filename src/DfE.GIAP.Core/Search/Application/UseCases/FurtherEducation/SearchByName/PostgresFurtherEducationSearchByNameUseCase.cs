using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByName;

internal sealed class PostgresFurtherEducationSearchByNameUseCase : IUseCase<FurtherEducationSearchByNameRequest, SearchResponse<FurtherEducationLearners>>
{
    private readonly ILearnerSearchQuery<FurtherEducationLearners> _query;

    public PostgresFurtherEducationSearchByNameUseCase(ILearnerSearchQuery<FurtherEducationLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<FurtherEducationLearners>> HandleRequestAsync(FurtherEducationSearchByNameRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerNameSearch? search = SearchRequestTranslator.ToNameSearch(
            request.SearchKeywords, request.SearchCriteria, request.SortOrder, request.FilterRequests, request.Offset);

        if (search is null)
        {
            return SearchResponse<FurtherEducationLearners>.Create(FurtherEducationLearners.CreateEmpty(), totalResults: 0);
        }

        LearnerNameSearchResult<FurtherEducationLearners> result = await _query.SearchByNameAsync(search);

        return SearchResponse<FurtherEducationLearners>.Create(
            result.Learners,
            SearchRequestTranslator.ToSearchFacets(result.Facets, request.SearchCriteria!.Facets),
            result.Learners.Count);
    }
}
