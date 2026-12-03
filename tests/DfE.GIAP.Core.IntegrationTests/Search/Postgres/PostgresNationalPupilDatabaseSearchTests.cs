using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.Core.Search.Application.Models.Filter;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Models.Sort;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.Models;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.NationalPupilDatabase.SearchByUniquePupilNumber;
using DfE.GIAP.Core.Search.Infrastructure.Postgres;
using DfE.GIAP.SharedTests.Postgres;
using Microsoft.EntityFrameworkCore;

namespace DfE.GIAP.Core.IntegrationTests.Search.Postgres;

[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class PostgresNationalPupilDatabaseSearchTests(GiapPostgresFixture postgres) : IAsyncLifetime
{
    private static readonly string[] s_sortFields = ["Forename", "Middlenames", "Surname", "Sex", "DOB", "search.score()"];

    public async Task InitializeAsync()
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        await dbContext.NpdPupilRecords.ExecuteDeleteAsync();
        await dbContext.NpdPupils.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SearchByName_MatchesAnyWordInTheForenameOrSurname_BestMatchFirst()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Jones"),
            CreatePupil("P2", "Alex", "Smith"),
            CreatePupil("P3", "Sam", "Smith"),
            CreatePupil("P4", "Kim", "Brown"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("alex SMITH");

        Assert.Equal("P2", Refs(response)[0]);
        Assert.Equivalent(new[] { "P1", "P2", "P3" }, Refs(response));
        Assert.Equal(3, response.TotalNumberOfResults.Count);
    }

    [Fact]
    public async Task SearchByName_MatchesWholeWordsOnly_AndNotMiddleNames()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alexander", "Smithson", middleNames: "Alex"),
            CreatePupil("P2", "Alex", "Brown"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("alex smith");

        Assert.Equal(["P2"], Refs(response));
    }

    [Fact]
    public async Task SearchByName_MatchesAPrefix()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith"),
            CreatePupil("P2", "Sam", "Smithson"),
            CreatePupil("P3", "Kim", "Brown"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("smi*", sortField: "Surname", sortDirection: "asc");

        Assert.Equal(["P1", "P2"], Refs(response));
    }

    [Fact]
    public async Task SearchByName_MatchesPartOfAHyphenatedName()
    {
        await AddPupilsAsync(CreatePupil("P1", "Alex", "Smith-Jones"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("jones");

        Assert.Equal(["P1"], Refs(response));
    }

    [Fact]
    public async Task SearchByName_AppliesTheFilters()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", sex: "M", dob: new DateOnly(2015, 3, 9)),
            CreatePupil("P2", "Alex", "Smith", sex: "F", dob: new DateOnly(2015, 3, 9)),
            CreatePupil("P3", "Alex", "Smith", sex: "M", dob: new DateOnly(2015, 4, 9)),
            CreatePupil("P4", "Alex", "Jones", sex: "M", dob: new DateOnly(2015, 3, 9)));

        Assert.Equal(["P1", "P3"], Refs(await SearchByNameAsync("alex", filters:
        [
            new FilterRequest("SurnameLC", ["smith"]),
            new FilterRequest("Sex", ["M"])
        ])));
        Assert.Equal(["P1", "P2", "P4"], Refs(await SearchByNameAsync("alex", filters: [new FilterRequest("DOBYearMonth", ["2015-03"])])));
        Assert.Equal(["P1", "P2", "P3", "P4"], Refs(await SearchByNameAsync("alex", filters: [new FilterRequest("DOBYear", ["2015"])])));
        Assert.Equal(["P3"], Refs(await SearchByNameAsync("alex", filters: [new FilterRequest("DOB", ["2015-04-09T00:00:00.000Z"])])));
    }

    [Fact]
    public async Task SearchByName_CountsTheFacetsOverAllMatches()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", middleNames: "Jo", sex: "M"),
            CreatePupil("P2", "Alex", "SMITH", sex: "F"),
            CreatePupil("P3", "Alex", "Jones", sex: "M"),
            CreatePupil("P4", "Kim", "Smith", sex: "F"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("alex", size: 1);

        Assert.Single(Refs(response));
        Assert.Equivalent(
            new Dictionary<string, (string, long?)[]>
            {
                ["ForenameLC"] = [("alex", 3)],
                ["MiddlenamesLC"] = [("jo", 1)],
                ["Sex"] = [("M", 2), ("F", 1)],
                ["SurnameLC"] = [("smith", 2), ("jones", 1)]
            },
            response.FacetedResults.Facets.ToDictionary(
                facet => facet.Name,
                facet => facet.Results.Select(result => (result.Value, result.Count)).ToArray()),
            strict: true);
    }

    [Fact]
    public async Task SearchByName_SplitsNameFacetsIntoWords()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith-Jones", middleNames: "Mary  Ann-Mary"),
            CreatePupil("P2", "Alex", "van der Berg", middleNames: "Ann"),
            CreatePupil("P3", "Alex", "O’Brien"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("alex");

        Dictionary<string, (string, long?)[]> facets = response.FacetedResults.Facets.ToDictionary(
            facet => facet.Name,
            facet => facet.Results.Select(result => (result.Value, result.Count)).ToArray());
        Assert.Equal([("ann", 2), ("mary", 1)], facets["MiddlenamesLC"]);
        Assert.Equal(
            [("berg", 1), ("der", 1), ("jones", 1), ("o'brien", 1), ("smith", 1), ("van", 1)],
            facets["SurnameLC"]);
    }

    [Fact]
    public async Task SearchByName_FiltersOnAWordOfAName()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith-Jones"),
            CreatePupil("P2", "Alex", "Jones"),
            CreatePupil("P3", "Alex", "Jonesy"),
            CreatePupil("P4", "Alex", "O’Brien"));

        Assert.Equal(["P1", "P2"], Refs(await SearchByNameAsync("alex", filters: [new FilterRequest("SurnameLC", ["jones"])])));
        Assert.Equal(["P4"], Refs(await SearchByNameAsync("alex", filters: [new FilterRequest("SurnameLC", ["o'brien"])])));
    }

    [Fact]
    public async Task SearchByName_ReturnsNothing_WhenNothingMatches()
    {
        await AddPupilsAsync(CreatePupil("P1", "Alex", "Smith"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByNameAsync("kim");

        Assert.Empty(Refs(response));
        Assert.Empty(response.FacetedResults.Facets);
        Assert.Equal(0, response.TotalNumberOfResults.Count);
    }

    [Fact]
    public async Task SearchByName_SortsMissingValuesFirst_WhenAscending()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", middleNames: "Bo"),
            CreatePupil("P2", "Alex", "Smith", middleNames: null),
            CreatePupil("P3", "Alex", "Smith", middleNames: "al"));

        Assert.Equal(["P2", "P3", "P1"], Refs(await SearchByNameAsync("alex", sortField: "Middlenames", sortDirection: "asc")));
        Assert.Equal(["P1", "P3", "P2"], Refs(await SearchByNameAsync("alex", sortField: "Middlenames", sortDirection: "desc")));
    }

    [Fact]
    public async Task SearchByName_PagesWithTheOffsetAndSize()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", dob: new DateOnly(2015, 1, 1)),
            CreatePupil("P2", "Alex", "Smith", dob: new DateOnly(2015, 1, 2)),
            CreatePupil("P3", "Alex", "Smith", dob: new DateOnly(2015, 1, 3)));

        Assert.Equal(["P2"], Refs(await SearchByNameAsync("alex", sortField: "DOB", sortDirection: "asc", offset: 1, size: 1)));
    }

    [Fact]
    public async Task SearchByName_LeavesOutPupilsMissingWhatTheResultsNeed()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith"),
            CreatePupil("P2", "Alex", "Smith") with { Dob = null },
            CreatePupil("P3", "Alex", "Smith") with { LaCode = null },
            CreatePupil("P4", "Alex", "Smith") with { Upn = "not a UPN" });

        Assert.Equal(["P1"], Refs(await SearchByNameAsync("alex")));
    }

    [Fact]
    public async Task SearchByUpn_MatchesEachUpnIgnoringCase()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith"),
            CreatePupil("P2", "Sam", "Smith"),
            CreatePupil("P3", "Kim", "Brown"));

        SearchResponse<NationalPupilDatabaseLearners> response = await SearchByUpnAsync(Upn("P1").ToLowerInvariant(), Upn("P3"), "A000000000000");

        Assert.Equal(["P1", "P3"], Refs(response));
        Assert.Equal(2, response.TotalNumberOfResults.Count);
        Assert.Empty(response.FacetedResults.Facets);
    }

    [Fact]
    public async Task SearchByUpn_ReturnsEveryPupilWithTheUpn()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith"),
            CreatePupil("P2", "Alex", "Smith") with { Upn = Upn("P1") });

        Assert.Equal(2, (await SearchByUpnAsync(Upn("P1"))).LearnerSearchResults.Count);
    }

    private async Task<SearchResponse<NationalPupilDatabaseLearners>> SearchByNameAsync(
        string keywords,
        string sortField = "search.score()",
        string sortDirection = "desc",
        IList<FilterRequest>? filters = null,
        int offset = 0,
        int size = 1000)
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        PostgresNationalPupilDatabaseSearchByNameUseCase useCase = new(new NationalPupilDatabaseSearchQuery(dbContext));

        return await useCase.HandleRequestAsync(new NationalPupilDatabaseSearchByNameRequest
        {
            SearchKeywords = keywords,
            SearchCriteria = new SearchCriteria
            {
                Index = "idx-pupil-noskill-v2-a",
                SearchFields = ["Forename", "Surname"],
                Facets = ["ForenameLC", "MiddlenamesLC", "Sex", "SurnameLC"],
                Size = size
            },
            SortOrder = SortOrder.Create(sortField, sortDirection, s_sortFields),
            FilterRequests = filters,
            Offset = offset
        });
    }

    private async Task<SearchResponse<NationalPupilDatabaseLearners>> SearchByUpnAsync(params string[] upns)
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        PostgresNationalPupilDatabaseSearchByUniquePupilNumberUseCase useCase = new(new NationalPupilDatabaseSearchQuery(dbContext));

        return await useCase.HandleRequestAsync(new NationalPupilDatabaseSearchByUniquePupilNumberRequest
        {
            UniquePupilNumbers = upns,
            SearchCriteria = new SearchCriteria { Index = "idx-pupil-noskill-v2-a", SearchFields = ["UPN"], Size = 10000 },
            Sort = SortOrder.Create("search.score()", "desc", s_sortFields)
        });
    }

    private async Task AddPupilsAsync(params NpdPupilRow[] pupils)
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        dbContext.NpdPupils.AddRange(pupils.Select(p => new NpdPupil
        {
            PupilMatchingRef = p.PupilMatchingRef,
            Upn = p.Upn,
            LaCode = p.LaCode,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = p.Surname,
            Forename = p.Forename,
            MiddleNames = p.MiddleNames,
            Sex = p.Sex,
            Dob = p.Dob
        }));
        await dbContext.SaveChangesAsync();
    }

    private static NpdPupilRow CreatePupil(
        string pupilMatchingRef,
        string forename,
        string surname,
        string? middleNames = null,
        string sex = "M",
        DateOnly? dob = null) =>
        new(pupilMatchingRef, Upn(pupilMatchingRef), forename, middleNames, surname, sex, dob ?? new DateOnly(2015, 1, 1), LaCode: 201);

    // Ends with the pupil matching ref's number, so results can be traced back to the pupil.
    private static string Upn(string pupilMatchingRef) => $"A{int.Parse(pupilMatchingRef[1..]):D12}";

    private static string[] Refs(SearchResponse<NationalPupilDatabaseLearners> response) =>
        [.. response.LearnerSearchResults.Values.Select(learner => $"P{int.Parse(learner.Identifier.Value[1..])}")];

    private sealed record NpdPupilRow(
        string PupilMatchingRef,
        string? Upn,
        string Forename,
        string? MiddleNames,
        string Surname,
        string Sex,
        DateOnly? Dob,
        int? LaCode);
}
