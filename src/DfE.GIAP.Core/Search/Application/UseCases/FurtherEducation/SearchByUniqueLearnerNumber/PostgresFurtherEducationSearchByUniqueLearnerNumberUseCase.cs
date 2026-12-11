using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByUniqueLearnerNumber;

internal sealed class PostgresFurtherEducationSearchByUniqueLearnerNumberUseCase : IUseCase<FurtherEducationSearchByUniqueLearnerNumberRequest, SearchResponse<FurtherEducationLearners>>
{
    private readonly ILearnerSearchQuery<FurtherEducationLearners> _query;

    public PostgresFurtherEducationSearchByUniqueLearnerNumberUseCase(ILearnerSearchQuery<FurtherEducationLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<FurtherEducationLearners>> HandleRequestAsync(FurtherEducationSearchByUniqueLearnerNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerIdentifierSearch? search = SearchRequestTranslator.ToIdentifierSearch(
            request.UniqueLearnerNumbers, request.SearchCriteria, request.Sort, request.Offset);

        FurtherEducationLearners learners = search is null
            ? FurtherEducationLearners.CreateEmpty()
            : await _query.SearchByIdentifierAsync(search);

        return SearchResponse<FurtherEducationLearners>.Create(learners, totalResults: learners.Count);
    }
}
