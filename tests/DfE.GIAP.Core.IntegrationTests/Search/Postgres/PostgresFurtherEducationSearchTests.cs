using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.Core.Search.Application.Models.Search;
using DfE.GIAP.Core.Search.Application.Models.Sort;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByName;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.SearchByUniqueLearnerNumber;
using DfE.GIAP.Core.Search.Infrastructure.Postgres;
using DfE.GIAP.SharedTests.Postgres;
using Microsoft.EntityFrameworkCore;
using LearnerEntity = DfE.GIAP.Core.Common.Infrastructure.Postgres.Models.FurtherEducationLearner;

namespace DfE.GIAP.Core.IntegrationTests.Search.Postgres;

[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class PostgresFurtherEducationSearchTests(GiapPostgresFixture postgres) : IAsyncLifetime
{
    private static readonly string[] s_sortFields = ["Forename", "Surname", "Sex", "DOB", "search.score()"];

    public async Task InitializeAsync()
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        await dbContext.FurtherEducationLearnerRecords.ExecuteDeleteAsync();
        await dbContext.FurtherEducationLearners.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SearchByName_ReturnsMatchingLearnersAndFacets()
    {
        await AddLearnersAsync(
            CreateLearner("1000000001", "Alex", "Smith", "M"),
            CreateLearner("1000000002", "Sam", "Smith", "F"),
            CreateLearner("1000000003", "Kim", "Jones", "F"));

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        SearchResponse<FurtherEducationLearners> response = await new PostgresFurtherEducationSearchByNameUseCase(new FurtherEducationSearchQuery(dbContext))
            .HandleRequestAsync(new FurtherEducationSearchByNameRequest
            {
                SearchKeywords = "smith",
                SearchCriteria = new SearchCriteria { Index = "idx-further-education-v3-a", Facets = ["ForenameLC", "SurnameLC", "Sex"], Size = 1000 },
                SortOrder = SortOrder.Create("Forename", "asc", s_sortFields)
            });

        Assert.Equal(
            [1000000001L, 1000000002L],
            response.LearnerSearchResults.Learners.Select(learner => learner.Identifier.UniqueLearnerNumber));
        Assert.Equal(["ForenameLC", "SurnameLC", "Sex"], response.FacetedResults.Facets.Select(facet => facet.Name));
        Assert.Equal(2, response.TotalNumberOfResults.Count);
    }

    [Fact]
    public async Task SearchByUln_ReturnsMatchingLearners()
    {
        await AddLearnersAsync(
            CreateLearner("1000000001", "Alex", "Smith", "M"),
            CreateLearner("1000000002", "Sam", "Smith", "F"));

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        SearchResponse<FurtherEducationLearners> response = await new PostgresFurtherEducationSearchByUniqueLearnerNumberUseCase(new FurtherEducationSearchQuery(dbContext))
            .HandleRequestAsync(new FurtherEducationSearchByUniqueLearnerNumberRequest
            {
                UniqueLearnerNumbers = ["1000000002", "9999999999"],
                SearchCriteria = new SearchCriteria { Index = "idx-further-education-v3-a", SearchFields = ["ULN"], Size = 10000 },
                Sort = SortOrder.Create("search.score()", "desc", s_sortFields)
            });

        FurtherEducationLearner learner = Assert.Single(response.LearnerSearchResults.Learners);
        Assert.Equal(1000000002L, learner.Identifier.UniqueLearnerNumber);
        Assert.Equal("F", learner.Characteristics.Sex.ToString());
    }

    private async Task AddLearnersAsync(params LearnerEntity[] learners)
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        dbContext.FurtherEducationLearners.AddRange(learners);
        await dbContext.SaveChangesAsync();
    }

    private static LearnerEntity CreateLearner(string uln, string forename, string surname, string sex) =>
        new()
        {
            Uln = uln,
            Surname = surname,
            Forename = forename,
            Sex = sex,
            Dob = new DateOnly(2005, 1, 1)
        };
}
