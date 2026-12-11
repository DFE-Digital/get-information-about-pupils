using DfE.GIAP.Core.Search.Application.Models.Search.Facets;

namespace DfE.GIAP.Core.Search.Application.Postgres;

public interface ILearnerSearchQuery<TLearners>
{
    Task<LearnerNameSearchResult<TLearners>> SearchByNameAsync(LearnerNameSearch search, CancellationToken cancellationToken = default);

    Task<TLearners> SearchByIdentifierAsync(LearnerIdentifierSearch search, CancellationToken cancellationToken = default);
}

public sealed record LearnerNameSearchResult<TLearners>(
    TLearners Learners,
    IReadOnlyDictionary<LearnerFacet, IReadOnlyList<FacetResult>> Facets);
