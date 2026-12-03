using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.Models;

namespace DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByUniquePupilNumber;

internal sealed class PostgresNationalPupilDatabaseSearchByUniquePupilNumberUseCase : IUseCase<NationalPupilDatabaseSearchByUniquePupilNumberRequest, SearchResponse<NationalPupilDatabaseLearners>>
{
    private readonly ILearnerSearchQuery<NationalPupilDatabaseLearners> _query;

    public PostgresNationalPupilDatabaseSearchByUniquePupilNumberUseCase(ILearnerSearchQuery<NationalPupilDatabaseLearners> query)
    {
        ArgumentNullException.ThrowIfNull(query);
        _query = query;
    }

    public async Task<SearchResponse<NationalPupilDatabaseLearners>> HandleRequestAsync(NationalPupilDatabaseSearchByUniquePupilNumberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        LearnerIdentifierSearch? search = SearchRequestTranslator.ToIdentifierSearch(
            request.UniquePupilNumbers, request.SearchCriteria, request.Sort, request.Offset);

        NationalPupilDatabaseLearners learners = search is null
            ? NationalPupilDatabaseLearners.CreateEmpty()
            : await _query.SearchByIdentifierAsync(search);

        return SearchResponse<NationalPupilDatabaseLearners>.Create(learners, totalResults: learners.Count);
    }
}
