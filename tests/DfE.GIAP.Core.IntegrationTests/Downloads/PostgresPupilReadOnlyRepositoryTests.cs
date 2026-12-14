using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Downloads.Application.Models;
using DfE.GIAP.Core.Downloads.Infrastructure.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.Repositories.Mappers;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.SharedTests.Postgres;
using Microsoft.EntityFrameworkCore;
using PostgresPupilPremiumPupil = DfE.GIAP.Core.Common.Infrastructure.Postgres.Models.PupilPremiumPupil;
using PupilPremiumPupil = DfE.GIAP.Core.Downloads.Application.Models.PupilPremiumPupil;

namespace DfE.GIAP.Core.IntegrationTests.Downloads;

[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class PostgresPupilReadOnlyRepositoryTests(GiapPostgresFixture postgres) : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        await dbContext.NpdPupilRecords.ExecuteDeleteAsync();
        await dbContext.NpdPupils.ExecuteDeleteAsync();
        await dbContext.PupilPremiumPupils.ExecuteDeleteAsync();
        await dbContext.FurtherEducationLearnerRecords.ExecuteDeleteAsync();
        await dbContext.FurtherEducationLearners.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task NationalPupils_AreFoundByUpn_WithTheirOwnRecords()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            // P1 and P2 share a UPN; P3 has another
            dbContext.NpdPupils.AddRange(NpdPupil("P2", "A000000000001"), NpdPupil("P1", "A000000000001"), NpdPupil("P3", "A000000000003"));
            await dbContext.SaveChangesAsync();
            dbContext.NpdPupilRecords.AddRange(
                NpdRecord("P1", NpdDataset.Ks2, "2024/2025"),
                NpdRecord("P1", NpdDataset.CensusAutumn, "2024/2025"),
                NpdRecord("P2", NpdDataset.Ks2, "2023/2024"),
                NpdRecord("P3", NpdDataset.Ks2, "2024/2025"));
            await dbContext.SaveChangesAsync();
        }

        await using GiapDbContext context = postgres.CreateDbContext();
        List<NationalPupil> pupils = [.. await new PostgresNationalPupilReadOnlyRepository(context, new NationalPupilDtoToEntityMapper())
            .GetPupilsByIdsAsync(["A000000000001", "A000000000001", "A999999999999"])];

        Assert.Equal(["P1", "P2"], pupils.Select(p => p.PupilMatchingRef));
        Assert.Equal(["2024/2025"], pupils[0].KeyStage2!.Select(e => e.ACADYR));
        Assert.Equal(["2024/2025"], pupils[0].CensusAutumn!.Select(e => e.AcademicYear));
        Assert.Equal(["2023/2024"], pupils[1].KeyStage2!.Select(e => e.ACADYR));
        Assert.Empty(pupils[1].CensusAutumn!);
        Assert.Equal(201, pupils[0].LA);
        Assert.Equal(new DateTime(2015, 2, 1), pupils[0].DOB);
    }

    [Fact]
    public async Task NationalPupils_NoneForNoUpns()
    {
        await using GiapDbContext context = postgres.CreateDbContext();

        Assert.Empty(await new PostgresNationalPupilReadOnlyRepository(context, new NationalPupilDtoToEntityMapper()).GetPupilsByIdsAsync([]));
    }

    [Fact]
    public async Task PupilPremiumPupils_AreFoundByUpn()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            dbContext.PupilPremiumPupils.AddRange(
                PupilPremiumPupil("P1", "A000000000001"),
                PupilPremiumPupil("P2", "A000000000001"),
                PupilPremiumPupil("P3", "A000000000003"));
            await dbContext.SaveChangesAsync();
        }

        await using GiapDbContext context = postgres.CreateDbContext();
        List<PupilPremiumPupil> pupils = [.. await new PostgresPupilPremiumReadOnlyRepository(context, new PupilPremiumDtoToEntityMapper())
            .GetPupilsByIdsAsync(["A000000000001"])];

        Assert.Equal(2, pupils.Count);
        Assert.All(pupils, p => Assert.Equal("A000000000001", p.UniquePupilNumber));
        Assert.All(pupils, p => Assert.Equal(1, Assert.Single(p.PupilPremium).DeprivationPupilPremium));
    }

    [Fact]
    public async Task FurtherEducationLearners_AreFoundByUln_WithTheirOwnRecords()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            dbContext.FurtherEducationLearners.AddRange(Learner("1000000001"), Learner("1000000002"));
            await dbContext.SaveChangesAsync();
            dbContext.FurtherEducationLearnerRecords.AddRange(
                FeRecord("1000000001", FurtherEducationDataset.PupilPremium, "2024/2025"),
                FeRecord("1000000001", FurtherEducationDataset.SpecialEducationalNeeds, "2024/2025"),
                FeRecord("1000000002", FurtherEducationDataset.PupilPremium, "2024/2025"));
            await dbContext.SaveChangesAsync();
        }

        await using GiapDbContext context = postgres.CreateDbContext();
        FurtherEducationPupil learner = Assert.Single(await new PostgresFurtherEducationReadOnlyRepository(context, new FurtherEducationPupilDtoToEntityMapper())
            .GetPupilsByIdsAsync(["1000000001"]));

        Assert.Equal("1000000001", learner.UniqueLearnerNumber);
        Assert.Equal("2024/25", Assert.Single(learner.PupilPremium!).AcademicYear);
        Assert.Equal("K", Assert.Single(learner.specialEducationalNeeds!).Provision);
    }

    private static NpdPupil NpdPupil(string pupilMatchingRef, string upn) =>
        new()
        {
            PupilMatchingRef = pupilMatchingRef,
            Upn = upn,
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = null,
            Sex = "M",
            Dob = new DateOnly(2015, 2, 1)
        };

    private static NpdPupilRecord NpdRecord(string pupilMatchingRef, NpdDataset dataset, string academicYear) =>
        new()
        {
            PupilMatchingRef = pupilMatchingRef,
            Dataset = dataset,
            AcademicYear = academicYear,
            IngestVersion = IngestVersion.Final,
            Upn = null,
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = null,
            Sex = "M",
            Dob = new DateOnly(2015, 2, 1),
            Data = dataset == NpdDataset.CensusAutumn
                ? $$"""[{"AcademicYear":"{{academicYear}}","PupilMatchingRef":"{{pupilMatchingRef}}","DOB":"2015-02-01T00:00:00.000Z"}]"""
                : $$"""[{"ACADYR":"{{academicYear}}","PupilMatchingRef":"{{pupilMatchingRef}}","DOB":"2015-02-01T00:00:00.000Z"}]"""
        };

    private static PostgresPupilPremiumPupil PupilPremiumPupil(string pupilMatchingRef, string upn) =>
        new()
        {
            PupilMatchingRef = pupilMatchingRef,
            Upn = upn,
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = null,
            Sex = "M",
            Dob = new DateOnly(2015, 2, 1),
            SourceFlag = "C",
            Data = $$"""[{"UPN":"{{upn}}","DeprivationPupilPremium":"1","DOB":"2015-02-01T00:00:00.000Z"}]"""
        };

    private static FurtherEducationLearner Learner(string uln) =>
        new()
        {
            Uln = uln,
            Surname = "Smith",
            Forename = "Alex",
            Sex = "M",
            Dob = new DateOnly(2008, 2, 1)
        };

    private static FurtherEducationLearnerRecord FeRecord(string uln, FurtherEducationDataset dataset, string academicYear) =>
        new()
        {
            Uln = uln,
            Dataset = dataset,
            AcademicYear = academicYear,
            Surname = "Smith",
            Forename = "Alex",
            Sex = "M",
            Dob = new DateOnly(2008, 2, 1),
            Data = dataset == FurtherEducationDataset.PupilPremium
                ? $$"""[{"ULN":"{{uln}}","ACAD_YEAR":"2024/25","Pupil_Premium_FTE":"1"}]"""
                : $$"""[{"ULN":"{{uln}}","ACAD_YEAR":"2024/25","SEN_PROVISION":"K"}]"""
        };
}
