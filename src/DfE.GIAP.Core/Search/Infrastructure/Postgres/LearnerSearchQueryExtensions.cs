using System.Linq.Expressions;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Postgres;
using Microsoft.EntityFrameworkCore;

namespace DfE.GIAP.Core.Search.Infrastructure.Postgres;

/// <summary>
/// Name and identifier searches over a learner table, behaving as the Azure Search indexes did.
/// </summary>
internal static class LearnerSearchQueryExtensions
{
    private const string TextSearchConfiguration = "simple";

    // Azure Search returns the 10 most common values of each facet unless asked for more.
    private const int FacetSize = 10;

    public static async Task<(List<LearnerSearchRow> Rows, IReadOnlyDictionary<LearnerFacet, IReadOnlyList<FacetResult>> Facets)>
        SearchByNameAsync(this IQueryable<LearnerSearchRow> rows, LearnerNameSearch search, CancellationToken cancellationToken)
    {
        string tsQuery = ToTsQuery(search.Terms);

        IQueryable<LearnerSearchRow> matches = rows
            .Where(r => r.NameSearchVector.Matches(EF.Functions.ToTsQuery(TextSearchConfiguration, tsQuery)))
            .ApplyFilters(search.Filters);

        List<LearnerSearchRow> page = await matches
            .ApplySort(search.Sort, tsQuery)
            .Skip(search.Offset)
            .Take(search.Size)
            .ToListAsync(cancellationToken);

        Dictionary<LearnerFacet, IReadOnlyList<FacetResult>> facets = [];

        // Azure Search's facets were dropped when nothing matched.
        if (page.Count > 0)
        {
            // One at a time, as a DbContext can't run queries concurrently.
            foreach (LearnerFacet facet in search.Facets)
            {
                facets[facet] = await matches.GetFacetAsync(facet, cancellationToken);
            }
        }

        return (page, facets);
    }

    public static Task<List<LearnerSearchRow>> SearchByIdentifierAsync(
        this IQueryable<LearnerSearchRow> rows, LearnerIdentifierSearch search, CancellationToken cancellationToken)
    {
        string[] identifiers = [.. search.Identifiers];

        return rows
            .Where(r => identifiers.Contains(r.Identifier!))
            .ApplySort(search.Sort, tsQuery: null)
            .Skip(search.Offset)
            .Take(search.Size)
            .ToListAsync(cancellationToken);
    }

    // Matches any of the terms, as Azure Search's SearchMode.Any did. Terms are only letters and digits, so they
    // can't carry tsquery operators.
    internal static string ToTsQuery(IReadOnlyList<SearchTerm> terms) =>
        string.Join(" | ", terms.Select(term => term.IsPrefix ? $"{term.Word}:*" : term.Word));

    // A name filter matches a learner with any of its values among the words of that name, as Azure Search's
    // SurnameLC/any(s: s eq '...') did.
    private static IQueryable<LearnerSearchRow> ApplyFilters(this IQueryable<LearnerSearchRow> rows, LearnerSearchFilters filters)
    {
        if (filters.Forenames.Count > 0)
        {
            string[] forenames = [.. filters.Forenames];
            rows = rows.Where(r => r.ForenameParts.Any(part => forenames.Contains(part)));
        }

        if (filters.MiddleNames.Count > 0)
        {
            string[] middleNames = [.. filters.MiddleNames];
            rows = rows.Where(r => r.MiddleNameParts!.Any(part => middleNames.Contains(part)));
        }

        if (filters.Surnames.Count > 0)
        {
            string[] surnames = [.. filters.Surnames];
            rows = rows.Where(r => r.SurnameParts.Any(part => surnames.Contains(part)));
        }

        if (filters.Sexes.Count > 0)
        {
            string[] sexes = [.. filters.Sexes];
            rows = rows.Where(r => sexes.Contains(r.Sex!.ToUpper()));
        }

        if (filters.Dob is DateOnly dob)
        {
            rows = rows.Where(r => r.Dob == dob);
        }

        if (filters.DobYear is int year)
        {
            rows = rows.Where(r => r.Dob!.Value.Year == year);

            if (filters.DobMonth is int month)
            {
                rows = rows.Where(r => r.Dob!.Value.Month == month);
            }
        }

        return rows;
    }

    // Ties are broken by the key so paging is stable.
    private static IQueryable<LearnerSearchRow> ApplySort(this IQueryable<LearnerSearchRow> rows, LearnerSort sort, string? tsQuery)
    {
        bool descending = sort.Descending;

        IOrderedQueryable<LearnerSearchRow> ordered = sort.Field switch
        {
            // Every identifier match scored the same in Azure Search, so there's no relevance to order by.
            LearnerSortField.Relevance when tsQuery is null => rows.OrderBy(r => r.Key),
            LearnerSortField.Relevance => rows.OrderByDirection(
                r => r.NameSearchVector.Rank(EF.Functions.ToTsQuery(TextSearchConfiguration, tsQuery)), descending),
            LearnerSortField.Forename => rows.OrderByNullsFirst(r => r.Forename != null, r => r.Forename!.ToLower(), descending),
            LearnerSortField.MiddleNames => rows.OrderByNullsFirst(r => r.MiddleNames != null, r => r.MiddleNames!.ToLower(), descending),
            LearnerSortField.Surname => rows.OrderByNullsFirst(r => r.Surname != null, r => r.Surname!.ToLower(), descending),
            LearnerSortField.Sex => rows.OrderByNullsFirst(r => r.Sex != null, r => r.Sex!, descending),
            LearnerSortField.Dob => rows.OrderByNullsFirst(r => r.Dob != null, r => r.Dob!.Value, descending),
            _ => throw new ArgumentOutOfRangeException(nameof(sort), sort.Field, "Unknown sort field.")
        };

        return ordered.ThenBy(r => r.Key);
    }

    private static IOrderedQueryable<LearnerSearchRow> OrderByDirection<TKey>(
        this IQueryable<LearnerSearchRow> rows, Expression<Func<LearnerSearchRow, TKey>> key, bool descending) =>
        descending ? rows.OrderByDescending(key) : rows.OrderBy(key);

    // Azure Search sorts missing values first when ascending and last when descending; Postgres does the opposite.
    private static IOrderedQueryable<LearnerSearchRow> OrderByNullsFirst<TKey>(
        this IQueryable<LearnerSearchRow> rows,
        Expression<Func<LearnerSearchRow, bool>> hasValue,
        Expression<Func<LearnerSearchRow, TKey>> key,
        bool descending) =>
        descending
            ? rows.OrderByDescending(hasValue).ThenByDescending(key)
            : rows.OrderBy(hasValue).ThenBy(key);

    // Counts learners per value. A name facet's values are the words of the name, as in Azure Search's ForenameLC,
    // MiddlenamesLC and SurnameLC fields; fn_split_names leaves no word twice in a name, so each learner counts once.
    private static async Task<IReadOnlyList<FacetResult>> GetFacetAsync(
        this IQueryable<LearnerSearchRow> rows, LearnerFacet facet, CancellationToken cancellationToken)
    {
        IQueryable<string?> values = facet switch
        {
            LearnerFacet.Forename => rows.SelectMany(r => r.ForenameParts),
            LearnerFacet.MiddleNames => rows.SelectMany(r => r.MiddleNameParts!),
            LearnerFacet.Surname => rows.SelectMany(r => r.SurnameParts),
            LearnerFacet.Sex => rows.Select(r => r.Sex),
            _ => throw new ArgumentOutOfRangeException(nameof(facet), facet, "Unknown facet.")
        };

        var counts = await values
            .Where(v => v != null && v != "")
            .GroupBy(v => v)
            .Select(g => new { Value = g.Key!, Count = g.Count() })
            .OrderByDescending(c => c.Count)
            .ThenBy(c => c.Value)
            .Take(FacetSize)
            .ToListAsync(cancellationToken);

        return [.. counts.Select(c => new FacetResult(c.Value, c.Count))];
    }
}
