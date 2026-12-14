using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Downloads.Application.Models;
using DfE.GIAP.Core.Downloads.Infrastructure.DataTransferObjects;
using DfE.GIAP.Core.Downloads.Infrastructure.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.Repositories.Mappers;
using FluentAssertions;
using Newtonsoft.Json;
using PostgresPupilPremiumPupil = DfE.GIAP.Core.Common.Infrastructure.Postgres.Models.PupilPremiumPupil;
using PupilPremiumPupil = DfE.GIAP.Core.Downloads.Application.Models.PupilPremiumPupil;

namespace DfE.GIAP.Core.UnitTests.Downloads.Infrastructure.Repositories;

/// <summary>
/// Each test reads a pupil from Postgres and the document the old pipeline writes to Cosmos DB for the same pupil,
/// and checks the repositories would give the same pupil. The Cosmos DB documents have the types Spark inferred and
/// leave out empty values; Postgres has every value as a string and an empty value as null.
/// </summary>
public sealed class PostgresPupilDocumentsTests
{
    [Fact]
    public void NationalPupil_IsTheSameAsFromCosmosDb()
    {
        NpdPupil pupil = new()
        {
            PupilMatchingRef = "PMR1",
            Upn = "A000000000001",
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = null,
            Sex = "M",
            Dob = new DateOnly(2015, 2, 1)
        };

        NpdPupilRecord[] records =
        [
            NpdRecord(NpdDataset.Ks2, "2025/2026",
                """[{"ACADYR":"2025/2026","PupilMatchingRef":"PMR1","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","LA":"201","KS2_TOE_CODE":null}]"""),
            NpdRecord(NpdDataset.Ks2, "2024/2025",
                """[{"ACADYR":"2024/2025","PupilMatchingRef":"PMR1","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","LA":"201"}]"""),
            NpdRecord(NpdDataset.CensusAutumn, "2025/2026",
                """
                [
                    {"AcademicYear":"2025/2026","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","EntryDate":"2020-09-01T00:00:00.000Z","URN":"100000","DAFIndicator":"1","IDACI_S":"0.25"},
                    {"AcademicYear":"2025/2026","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","EntryDate":null,"URN":"100001","DAFIndicator":null,"IDACI_S":"0.5"}
                ]
                """)
        ];

        const string cosmosDocument = """
            {
                "id": "PMR1",
                "PupilMatchingRef": "PMR1",
                "UPN": "A000000000001",
                "LA": 201,
                "Estab": 3614,
                "URN": 100000,
                "Surname": "Smith",
                "Forename": "Alex",
                "Sex": "M",
                "DOB": "2015-02-01T00:00:00.000Z",
                "ConcatenatedName": "Alex Smith",
                "KS2": [
                    {"ACADYR":"2024/2025","PupilMatchingRef":"PMR1","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","LA":201},
                    {"ACADYR":"2025/2026","PupilMatchingRef":"PMR1","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","LA":201}
                ],
                "Census_Autumn": [
                    {"AcademicYear":"2025/2026","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","EntryDate":"2020-09-01T00:00:00.000Z","URN":100000,"DAFIndicator":1,"IDACI_S":0.25},
                    {"AcademicYear":"2025/2026","UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","URN":100001,"IDACI_S":0.5}
                ],
                "_ts": 1765000000
            }
            """;

        NationalPupilDtoToEntityMapper mapper = new();

        NationalPupil fromPostgres = mapper.Map(PostgresPupilDocuments.ToDto(pupil, records));
        NationalPupil fromCosmos = mapper.Map(FromCosmosDb<NationalPupilDto>(cosmosDocument));

        fromPostgres.Should().BeEquivalentTo(fromCosmos);
        fromPostgres.KeyStage2!.Select(e => e.ACADYR).Should().Equal("2024/2025", "2025/2026");
        fromPostgres.CensusAutumn!.Select(e => e.DisabilityAccessFundIndicator).Should().Equal(1, 0);
        fromPostgres.CensusSpring.Should().BeEmpty();
    }

    [Fact]
    public void PupilPremiumPupil_IsTheSameAsFromCosmosDb()
    {
        PostgresPupilPremiumPupil pupil = new()
        {
            PupilMatchingRef = "PMR1",
            Upn = "A000000000001",
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = "Sam",
            Sex = "F",
            Dob = new DateOnly(2015, 2, 1),
            SourceFlag = "C",
            Data = """
                [{"UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","NCYear":"5","DeprivationPupilPremium":"1","ServiceChildPremium":null,
                  "AdoptedfromCarePremium":"0","LookedAfterPremium":"0","PupilPremiumCashAmount":"1480.00","PupilPremiumFYStartDate":"01/04/2025"}]
                """
        };

        const string cosmosDocument = """
            {
                "id": "PMR1",
                "PupilMatchingRef": "PMR1",
                "UPN": "A000000000001",
                "LA": 201,
                "Estab": 3614,
                "URN": 100000,
                "Surname": "Smith",
                "Forename": "Alex",
                "Middlenames": "Sam",
                "Sex": "F",
                "DOB": "2015-02-01T00:00:00.000Z",
                "Source_flag": "C",
                "ConcatenatedName": "Alex Sam Smith",
                "Pupil_Premium": [
                    {"UPN":"A000000000001","DOB":"2015-02-01T00:00:00.000Z","NCYear":5,"DeprivationPupilPremium":1,
                     "AdoptedfromCarePremium":0,"LookedAfterPremium":0,"PupilPremiumCashAmount":"1480.00","PupilPremiumFYStartDate":"01/04/2025"}
                ]
            }
            """;

        PupilPremiumDtoToEntityMapper mapper = new();

        PupilPremiumPupil fromPostgres = mapper.Map(PostgresPupilDocuments.ToDto(pupil));
        PupilPremiumPupil fromCosmos = mapper.Map(FromCosmosDb<PupilPremiumPupilDto>(cosmosDocument));

        fromPostgres.Should().BeEquivalentTo(fromCosmos);
        fromPostgres.UniqueReferenceNumber.Should().Be("100000");
        fromPostgres.ConcatenatedName.Should().Be("Alex Sam Smith");
    }

    [Fact]
    public void FurtherEducationPupil_IsTheSameAsFromCosmosDb()
    {
        FurtherEducationLearner learner = new()
        {
            Uln = "1000000001",
            Surname = "Smith",
            Forename = "Alex",
            Sex = "M",
            Dob = new DateOnly(2008, 2, 1)
        };

        FurtherEducationLearnerRecord[] records =
        [
            FeRecord(FurtherEducationDataset.SpecialEducationalNeeds, "2025/2026",
                """[{"ULN":"1000000001","ACAD_YEAR":"2025/26","NCYear":"12","SEN_PROVISION":"K"}]"""),
            FeRecord(FurtherEducationDataset.PupilPremium, "2025/2026",
                """[{"ULN":"1000000001","ACAD_YEAR":"2025/26","NCYear":"12","Pupil_Premium_FTE":"0.5"}]"""),
            FeRecord(FurtherEducationDataset.PupilPremium, "2024/2025",
                """[{"ULN":"1000000001","ACAD_YEAR":"2024/25","NCYear":"11","Pupil_Premium_FTE":"1"}]""")
        ];

        const string cosmosDocument = """
            {
                "id": "1000000001",
                "ULN": "1000000001",
                "Surname": "Smith",
                "Forename": "Alex",
                "Sex": "M",
                "DOB": "2008-02-01T00:00:00.000Z",
                "ConcatenatedName": "Alex Smith",
                "Pupil_Premium": [
                    {"ULN":"1000000001","ACAD_YEAR":"2024/25","NCYear":11,"Pupil_Premium_FTE":1},
                    {"ULN":"1000000001","ACAD_YEAR":"2025/26","NCYear":12,"Pupil_Premium_FTE":0.5}
                ],
                "SEN": [
                    {"ULN":"1000000001","ACAD_YEAR":"2025/26","NCYear":12,"SEN_PROVISION":"K"}
                ]
            }
            """;

        FurtherEducationPupilDtoToEntityMapper mapper = new();

        FurtherEducationPupil fromPostgres = mapper.Map(PostgresPupilDocuments.ToDto(learner, records));
        FurtherEducationPupil fromCosmos = mapper.Map(FromCosmosDb<FurtherEducationPupilDto>(cosmosDocument));

        fromPostgres.Should().BeEquivalentTo(fromCosmos);
        fromPostgres.PupilPremium!.Select(e => e.AcademicYear).Should().Equal("2024/25", "2025/26");
        fromPostgres.specialEducationalNeeds.Should().ContainSingle();
    }

    [Fact]
    public void NationalPupil_WithNoRecordsOrIdentifyingFields_HasDefaults()
    {
        NpdPupil pupil = new()
        {
            PupilMatchingRef = "PMR1",
            Upn = null,
            LaCode = null,
            EstablishmentNumber = null,
            Urn = null,
            Surname = null,
            Forename = null,
            MiddleNames = null,
            Sex = null,
            Dob = null
        };

        NationalPupil result = new NationalPupilDtoToEntityMapper().Map(PostgresPupilDocuments.ToDto(pupil, []));

        result.PupilMatchingRef.Should().Be("PMR1");
        result.LA.Should().Be(0);
        result.DOB.Should().Be(default);
        result.KeyStage2.Should().BeEmpty();
    }

    // As the Cosmos DB SDK's default serializer reads a document
    private static T FromCosmosDb<T>(string document) => JsonConvert.DeserializeObject<T>(document)!;

    private static NpdPupilRecord NpdRecord(NpdDataset dataset, string academicYear, string data) =>
        new()
        {
            PupilMatchingRef = "PMR1",
            Dataset = dataset,
            AcademicYear = academicYear,
            IngestVersion = IngestVersion.Final,
            Upn = "A000000000001",
            LaCode = 201,
            EstablishmentNumber = 3614,
            Urn = 100000,
            Surname = "Smith",
            Forename = "Alex",
            MiddleNames = null,
            Sex = "M",
            Dob = new DateOnly(2015, 2, 1),
            Data = data
        };

    private static FurtherEducationLearnerRecord FeRecord(FurtherEducationDataset dataset, string academicYear, string data) =>
        new()
        {
            Uln = "1000000001",
            Dataset = dataset,
            AcademicYear = academicYear,
            Surname = "Smith",
            Forename = "Alex",
            Sex = "M",
            Dob = new DateOnly(2008, 2, 1),
            Data = data
        };
}
