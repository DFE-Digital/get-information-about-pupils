using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByUniquePupilNumber;

internal sealed class PostgresPupilPremiumSearchByUniquePupilNumberUseCase : IUseCase<PupilPremiumSearchByUniquePupilNumberRequest, SearchResponse<PupilPremiumLearners>>
{
    private readonly ILearnerSearchQuery<PupilPremiumLearners> _query;

    public PostgresPupilPremiumSearchByUniquePupilNumberUseCase(ILearnerSearchQuery<PupilPremiumLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<PupilPremiumLearners>> HandleRequestAsync(PupilPremiumSearchByUniquePupilNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerIdentifierSearch? search = SearchRequestTranslator.ToIdentifierSearch(
            request.UniquePupilNumbers, request.SearchCriteria, request.Sort, request.Offset);

        PupilPremiumLearners learners = search is null
            ? PupilPremiumLearners.CreateEmpty()
            : await _query.SearchByIdentifierAsync(search);

        return SearchResponse<PupilPremiumLearners>.Create(learners, totalResults: learners.Count);
    }
}
