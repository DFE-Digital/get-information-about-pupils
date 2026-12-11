using DfE.GIAP.Core.Search.Application.Models.Filter;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Models.Sort;
using DfE.GIAP.Core.Search.Application.Postgres;

namespace DfE.GIAP.Core.UnitTests.Search.Application.Postgres;

public sealed class SearchRequestTranslatorTests
{
    private static readonly string[] s_sortFields = ["Forename", "Middlenames", "Surname", "Sex", "DOB", "search.score()"];

    private static readonly SortOrder s_relevance = SortOrder.Create("search.score()", "desc", s_sortFields);

    private static readonly SearchCriteria s_criteria = new()
    {
        Index = "idx-pupil-noskill-v2-a",
        SearchFields = ["Forename", "Surname"],
        Facets = ["ForenameLC", "MiddlenamesLC", "Sex", "SurnameLC"],
        Size = 1000
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("- + \"")]
    public void ToNameSearch_ReturnsNull_WhenThereAreNoWords(string? keywords)
    {
        Assert.Null(SearchRequestTranslator.ToNameSearch(keywords, s_criteria, s_relevance, filters: null, offset: 0));
    }

    [Fact]
    public void ToNameSearch_TranslatesTheRequest()
    {
        LearnerNameSearch? search = SearchRequestTranslator.ToNameSearch(
            "Alex Smith", s_criteria, SortOrder.Create("Surname", "asc", s_sortFields), filters: null, offset: 20);

        Assert.Equivalent(
            new LearnerNameSearch(
                [new SearchTerm("alex"), new SearchTerm("smith")],
                LearnerSearchFilters.None,
                new LearnerSort(LearnerSortField.Surname, Descending: false),
                [LearnerFacet.Forename, LearnerFacet.MiddleNames, LearnerFacet.Sex, LearnerFacet.Surname],
                Offset: 20,
                Size: 1000),
            search,
            strict: true);
    }

    [Theory]
    [InlineData("smith", new[] { "smith" })]
    [InlineData("  SMITH  smith ", new[] { "smith" })]
    [InlineData("Smith-Jones", new[] { "smith", "jones" })]
    [InlineData("O'Brien", new[] { "o", "brien" })]
    [InlineData("+alex -smith \"zoë\"", new[] { "alex", "smith", "zoë" })]
    public void ParseTerms_SplitsWordsAndLowercasesThem(string keywords, string[] expected)
    {
        Assert.Equal(
            expected.Select(word => new SearchTerm(word)),
            SearchRequestTranslator.ParseTerms(keywords));
    }

    [Fact]
    public void ParseTerms_TreatsATrailingStarAsAPrefixSearch()
    {
        Assert.Equal(
            [new SearchTerm("smi", IsPrefix: true), new SearchTerm("alex")],
            SearchRequestTranslator.ParseTerms("smi* alex"));
    }

    [Fact]
    public void ToFilters_TranslatesTheWebAppsFilters()
    {
        LearnerSearchFilters filters = SearchRequestTranslator.ToFilters(
        [
            new FilterRequest("ForenameLC", ["Alex"]),
            new FilterRequest("MiddlenamesLC", ["jo"]),
            new FilterRequest("SurnameLC", ["smith", "SMITH", "jones"]),
            new FilterRequest("Sex", ["m", "F"]),
            new FilterRequest("DOB", ["2015-03-09T00:00:00.000Z"])
        ]);

        Assert.Equivalent(
            new LearnerSearchFilters
            {
                Forenames = ["alex"],
                MiddleNames = ["jo"],
                Surnames = ["smith", "jones"],
                Sexes = ["M", "F"],
                Dob = new DateOnly(2015, 3, 9)
            },
            filters,
            strict: true);
    }

    [Fact]
    public void ToFilters_TranslatesAYearOfBirth()
    {
        LearnerSearchFilters filters = SearchRequestTranslator.ToFilters([new FilterRequest("DOBYear", ["2015"])]);

        Assert.Equal(2015, filters.DobYear);
        Assert.Null(filters.DobMonth);
    }

    [Fact]
    public void ToFilters_TranslatesAMonthOfBirth()
    {
        LearnerSearchFilters filters = SearchRequestTranslator.ToFilters([new FilterRequest("DOBYearMonth", ["2015-03"])]);

        Assert.Equal(2015, filters.DobYear);
        Assert.Equal(3, filters.DobMonth);
    }

    [Fact]
    public void ToFilters_TreatsGenderAsSex()
    {
        Assert.Equal(["F"], SearchRequestTranslator.ToFilters([new FilterRequest("Gender", ["F"])]).Sexes);
    }

    [Fact]
    public void ToFilters_IgnoresAFilterWithNoValues()
    {
        Assert.Equal(
            LearnerSearchFilters.None,
            SearchRequestTranslator.ToFilters([new FilterRequest("SurnameLC", [" "])]));
    }

    [Fact]
    public void ToFilters_Throws_ForAnUnknownFilter()
    {
        Assert.Throws<ArgumentException>(() => SearchRequestTranslator.ToFilters([new FilterRequest("Postcode", ["AB1"])]));
    }

    [Fact]
    public void ToFilters_Throws_ForAMalformedMonthOfBirth()
    {
        Assert.Throws<ArgumentException>(() => SearchRequestTranslator.ToFilters([new FilterRequest("DOBYearMonth", ["2015"])]));
    }

    [Theory]
    [InlineData("search.score()", "desc", LearnerSortField.Relevance, true)]
    [InlineData("Forename", "asc", LearnerSortField.Forename, false)]
    [InlineData("Middlenames", "desc", LearnerSortField.MiddleNames, true)]
    [InlineData("Surname", "asc", LearnerSortField.Surname, false)]
    [InlineData("Sex", "asc", LearnerSortField.Sex, false)]
    [InlineData("DOB", "desc", LearnerSortField.Dob, true)]
    public void ToSort_TranslatesTheSortField(string field, string direction, LearnerSortField expectedField, bool expectedDescending)
    {
        Assert.Equal(
            new LearnerSort(expectedField, expectedDescending),
            SearchRequestTranslator.ToSort(SortOrder.Create(field, direction, s_sortFields)));
    }

    [Fact]
    public void ToIdentifierSearch_UppercasesAndDeduplicatesIdentifiers()
    {
        LearnerIdentifierSearch? search = SearchRequestTranslator.ToIdentifierSearch(
            [" a123456789012 ", "A123456789012", "", "B123456789012"], s_criteria, s_relevance, offset: 0);

        Assert.NotNull(search);
        Assert.Equal(["A123456789012", "B123456789012"], search.Identifiers);
        Assert.Equal(1000, search.Size);
    }

    [Fact]
    public void ToIdentifierSearch_ReturnsNull_WhenThereAreNoIdentifiers()
    {
        Assert.Null(SearchRequestTranslator.ToIdentifierSearch([" "], s_criteria, s_relevance, offset: 0));
    }

    [Fact]
    public void ToSearchFacets_UsesTheRequestedFacetNames()
    {
        FacetResult smith = new("smith", 2);
        FacetResult male = new("M", 3);

        SearchFacets facets = SearchRequestTranslator.ToSearchFacets(
            new Dictionary<LearnerFacet, IReadOnlyList<FacetResult>>
            {
                [LearnerFacet.Surname] = [smith],
                [LearnerFacet.Sex] = [male]
            },
            ["SurnameLC", "Sex"]);

        Assert.Collection(
            facets.Facets,
            facet =>
            {
                Assert.Equal("SurnameLC", facet.Name);
                Assert.Equal([smith], facet.Results);
            },
            facet =>
            {
                Assert.Equal("Sex", facet.Name);
                Assert.Equal([male], facet.Results);
            });
    }
}
