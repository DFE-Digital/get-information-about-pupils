using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Models.Sort;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.SearchByUniquePupilNumber;
using DfE.GIAP.Core.Search.Infrastructure.Postgres;
using DfE.GIAP.SharedTests.Postgres;
using Microsoft.EntityFrameworkCore;

namespace DfE.GIAP.Core.IntegrationTests.Search.Postgres;

[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class PostgresPupilPremiumSearchTests(GiapPostgresFixture postgres) : IAsyncLifetime
{
    private static readonly string[] s_sortFields = ["Forename", "Middlenames", "Surname", "Sex", "DOB", "search.score()"];

    public async Task InitializeAsync()
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        await dbContext.PupilPremiumPupils.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SearchByName_ReturnsMatchingPupilsAndFacets()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", "A000000000001"),
            CreatePupil("P2", "Sam", "Jones", "A000000000002"));

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        SearchResponse<PupilPremiumLearners> response = await new PostgresPupilPremiumSearchByNameUseCase(new PupilPremiumSearchQuery(dbContext))
            .HandleRequestAsync(new PupilPremiumSearchByNameRequest
            {
                SearchKeywords = "smith",
                SearchCriteria = new SearchCriteria { Index = "idx-pupil-premium-v3-a", Facets = ["SurnameLC"], Size = 1000 },
                SortOrder = SortOrder.Create("search.score()", "desc", s_sortFields)
            });

        PupilPremiumLearner learner = Assert.Single(response.LearnerSearchResults.Values);
        Assert.Equal("A000000000001", learner.Identifier.Value);
        Assert.Equal("Alex", learner.Name.FirstName);
        Assert.Equal(201, learner.LocalAuthority.Code);
        SearchFacet facet = Assert.Single(response.FacetedResults.Facets);
        Assert.Equal("SurnameLC", facet.Name);
        FacetResult result = Assert.Single(facet.Results);
        Assert.Equal(("smith", 1L), (result.Value, result.Count));
    }

    [Fact]
    public async Task SearchByUpn_ReturnsMatchingPupils()
    {
        await AddPupilsAsync(
            CreatePupil("P1", "Alex", "Smith", "A000000000001"),
            CreatePupil("P2", "Sam", "Jones", "A000000000002"));

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        SearchResponse<PupilPremiumLearners> response = await new PostgresPupilPremiumSearchByUniquePupilNumberUseCase(new PupilPremiumSearchQuery(dbContext))
            .HandleRequestAsync(new PupilPremiumSearchByUniquePupilNumberRequest
            {
                UniquePupilNumbers = ["a000000000002"],
                SearchCriteria = new SearchCriteria { Index = "idx-pupil-premium-v3-a", SearchFields = ["UPN"], Size = 10000 },
                Sort = SortOrder.Create("search.score()", "desc", s_sortFields)
            });

        Assert.Equal("A000000000002", Assert.Single(response.LearnerSearchResults.Values).Identifier.Value);
    }

    private async Task AddPupilsAsync(params PupilPremiumPupil[] pupils)
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        dbContext.PupilPremiumPupils.AddRange(pupils);
        await dbContext.SaveChangesAsync();
    }

    private static PupilPremiumPupil CreatePupil(string pupilMatchingRef, string forename, string surname, string upn) =>
        new()
        {
            PupilMatchingRef = pupilMatchingRef,
            Upn = upn,
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = surname,
            Forename = forename,
            MiddleNames = null,
            Sex = "F",
            Dob = new DateOnly(2015, 1, 1),
            SourceFlag = "Census",
            Data = "[]"
        };
}
