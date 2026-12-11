using System.Globalization;
using System.Text.RegularExpressions;
using DfE.GIAP.Core.Search.Application.Models.Filter;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Models.Sort;

namespace DfE.GIAP.Core.Search.Application.Postgres;

/// <summary>
/// Turns the search use case requests, which use Azure Search's index field names, into backend-neutral searches,
/// and the results back into the facet names the web app expects.
/// </summary>
internal static partial class SearchRequestTranslator
{
    private const string RelevanceSortField = "search.score()";

    private static readonly Dictionary<string, LearnerFacet> s_facetNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ForenameLC"] = LearnerFacet.Forename,
        ["MiddlenamesLC"] = LearnerFacet.MiddleNames,
        ["SurnameLC"] = LearnerFacet.Surname,
        ["Sex"] = LearnerFacet.Sex,
        ["Gender"] = LearnerFacet.Sex
    };

    private static readonly Dictionary<string, LearnerSortField> s_sortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [RelevanceSortField] = LearnerSortField.Relevance,
        ["Forename"] = LearnerSortField.Forename,
        ["Middlenames"] = LearnerSortField.MiddleNames,
        ["Surname"] = LearnerSortField.Surname,
        ["Sex"] = LearnerSortField.Sex,
        ["Gender"] = LearnerSortField.Sex,
        ["DOB"] = LearnerSortField.Dob
    };

    /// <returns><see langword="null"/> if the keywords have nothing to search for.</returns>
    public static LearnerNameSearch? ToNameSearch(
        string? keywords,
        SearchCriteria? criteria,
        SortOrder? sortOrder,
        IList<FilterRequest>? filters,
        int offset)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(sortOrder);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        IReadOnlyList<SearchTerm> terms = ParseTerms(keywords);

        if (terms.Count == 0)
        {
            return null;
        }

        return new LearnerNameSearch(
            terms,
            ToFilters(filters),
            ToSort(sortOrder),
            [.. criteria.Facets.Select(ToFacet).Distinct()],
            offset,
            criteria.Size);
    }

    /// <returns><see langword="null"/> if there are no identifiers.</returns>
    public static LearnerIdentifierSearch? ToIdentifierSearch(
        string[]? identifiers,
        SearchCriteria? criteria,
        SortOrder? sortOrder,
        int offset)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(sortOrder);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        // Azure Search matched identifiers case-insensitively; they're stored in upper case.
        string[] normalised =
        [
            .. (identifiers ?? [])
                .Where(identifier => !string.IsNullOrWhiteSpace(identifier))
                .Select(identifier => identifier.Trim().ToUpperInvariant())
                .Distinct()
        ];

        if (normalised.Length == 0)
        {
            return null;
        }

        return new LearnerIdentifierSearch(normalised, ToSort(sortOrder), offset, criteria.Size);
    }

    /// <summary>
    /// Names the facets as the request did, so the web app finds them where Azure Search put them.
    /// </summary>
    public static SearchFacets ToSearchFacets(
        IReadOnlyDictionary<LearnerFacet, IReadOnlyList<FacetResult>> facets,
        IEnumerable<string> requestedFacetNames)
    {
        ArgumentNullException.ThrowIfNull(facets);
        ArgumentNullException.ThrowIfNull(requestedFacetNames);

        return new SearchFacets(
            requestedFacetNames
                .Where(name => facets.ContainsKey(ToFacet(name)))
                .Select(name => new SearchFacet(name, [.. facets[ToFacet(name)]])));
    }

    // Azure Search's simple query syntax with SearchMode.Any matches any of the words. A trailing * makes a prefix
    // search; the other operators aren't supported, and their characters separate words.
    internal static IReadOnlyList<SearchTerm> ParseTerms(string? keywords)
    {
        if (string.IsNullOrWhiteSpace(keywords))
        {
            return [];
        }

        return
        [
            .. TermPattern().Matches(keywords)
                .Select(match => new SearchTerm(
                    match.Groups["word"].Value.ToLowerInvariant(),
                    IsPrefix: match.Groups["prefix"].Success))
                .Distinct()
        ];
    }

    internal static LearnerSearchFilters ToFilters(IList<FilterRequest>? filters)
    {
        LearnerSearchFilters result = LearnerSearchFilters.None;

        foreach (FilterRequest filter in filters ?? [])
        {
            string[] values =
            [
                .. filter.FilterValues
                    .Select(value => Convert.ToString(value, CultureInfo.InvariantCulture))
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => value!.Trim())
            ];

            if (values.Length == 0)
            {
                continue;
            }

            result = filter.FilterName.ToUpperInvariant() switch
            {
                "FORENAMELC" => result with { Forenames = ToLower(values) },
                "MIDDLENAMESLC" => result with { MiddleNames = ToLower(values) },
                "SURNAMELC" => result with { Surnames = ToLower(values) },
                "SEX" or "GENDER" => result with { Sexes = [.. values.Select(v => v.ToUpperInvariant()).Distinct()] },
                "DOB" => result with { Dob = ParseDob(SingleValue(filter, values)) },
                "DOBYEAR" => result with { DobYear = ParseInt(filter, SingleValue(filter, values)), DobMonth = null },
                "DOBYEARMONTH" => WithYearMonth(result, filter, SingleValue(filter, values)),
                _ => throw new ArgumentException($"Unknown search filter '{filter.FilterName}'.", nameof(filters))
            };
        }

        return result;
    }

    internal static LearnerSort ToSort(SortOrder sortOrder)
    {
        // SortOrder only exposes its Azure Search form, "<field> <asc|desc>".
        string value = sortOrder.Value;
        int separator = value.LastIndexOf(' ');
        string field = value[..separator];
        string direction = value[(separator + 1)..];

        if (!s_sortFields.TryGetValue(field, out LearnerSortField sortField))
        {
            throw new ArgumentException($"Unknown sort field '{field}'.", nameof(sortOrder));
        }

        return new LearnerSort(sortField, Descending: direction.Equals("desc", StringComparison.OrdinalIgnoreCase));
    }

    private static LearnerFacet ToFacet(string name) =>
        s_facetNames.TryGetValue(name, out LearnerFacet facet)
            ? facet
            : throw new ArgumentException($"Unknown search facet '{name}'.", nameof(name));

    private static string[] ToLower(string[] values) => [.. values.Select(v => v.ToLowerInvariant()).Distinct()];

    private static string SingleValue(FilterRequest filter, string[] values) =>
        values.Length == 1
            ? values[0]
            : throw new ArgumentException($"Search filter '{filter.FilterName}' takes one value.", nameof(filter));

    // The web app sends a full date of birth as an ISO 8601 UTC midnight, e.g. 2005-03-15T00:00:00.000Z.
    private static DateOnly ParseDob(string value) =>
        DateOnly.FromDateTime(DateTime.Parse(
            value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal));

    private static int ParseInt(FilterRequest filter, string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : throw new ArgumentException($"Search filter '{filter.FilterName}' must be a number.", nameof(filter));

    // e.g. 2005-03
    private static LearnerSearchFilters WithYearMonth(LearnerSearchFilters filters, FilterRequest filter, string value)
    {
        string[] parts = value.Split('-');

        if (parts.Length != 2)
        {
            throw new ArgumentException($"Search filter '{filter.FilterName}' must be a year and month.", nameof(filter));
        }

        return filters with { DobYear = ParseInt(filter, parts[0]), DobMonth = ParseInt(filter, parts[1]) };
    }

    [GeneratedRegex(@"(?<word>[\p{L}\p{N}]+)(?<prefix>\*)?")]
    private static partial Regex TermPattern();
}
