namespace DfE.GIAP.Core.Search.Application.Postgres;

/// <summary>
/// A search for learners whose forename or surname contains any of <see cref="Terms"/>.
/// </summary>
public sealed record LearnerNameSearch(
    IReadOnlyList<SearchTerm> Terms,
    LearnerSearchFilters Filters,
    LearnerSort Sort,
    IReadOnlyList<LearnerFacet> Facets,
    int Offset,
    int Size);

/// <param name="Word">Lowercase letters and digits only.</param>
/// <param name="IsPrefix">Matches any word starting with <paramref name="Word"/>, as <c>smi*</c> does in Azure Search.</param>
public sealed record SearchTerm(string Word, bool IsPrefix = false);
