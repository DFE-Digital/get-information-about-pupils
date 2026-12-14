using System.Globalization;
using System.Text.Json.Nodes;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Downloads.Infrastructure.DataTransferObjects;
using Newtonsoft.Json;
using PostgresPupilPremiumPupil = DfE.GIAP.Core.Common.Infrastructure.Postgres.Models.PupilPremiumPupil;

namespace DfE.GIAP.Core.Downloads.Infrastructure.Repositories;

/// <summary>
/// Rebuilds from Postgres the documents the old pipeline writes to Cosmos DB, and reads them into the same DTOs as the
/// Cosmos DB repositories, so both sources give the same pupils.
/// </summary>
internal static class PostgresPupilDocuments
{
    // The Cosmos DB SDK's default serializer, except that nulls are ignored: Postgres stores an empty value as null,
    // where the old pipeline left the field out of the document.
    private static readonly JsonSerializer _serializer = JsonSerializer.Create(new JsonSerializerSettings
    {
        NullValueHandling = NullValueHandling.Ignore
    });

    // The old pipeline's master_fields_from_type_mapping
    private static readonly Dictionary<NpdDataset, string> _npdDatasetFields = new()
    {
        [NpdDataset.CensusAutumn] = "Census_Autumn",
        [NpdDataset.CensusSpring] = "Census_Spring",
        [NpdDataset.CensusSummer] = "Census_Summer",
        [NpdDataset.Eyfsp] = "EYFSP",
        [NpdDataset.Phonics] = "Phonics",
        [NpdDataset.Ks1] = "KS1",
        [NpdDataset.Ks2] = "KS2",
        [NpdDataset.Ks4] = "KS4",
        [NpdDataset.Mtc] = "MTC"
    };

    private const string PupilPremiumField = "Pupil_Premium";

    private static readonly Dictionary<FurtherEducationDataset, string> _furtherEducationDatasetFields = new()
    {
        [FurtherEducationDataset.PupilPremium] = PupilPremiumField,
        [FurtherEducationDataset.SpecialEducationalNeeds] = "SEN"
    };

    public static NationalPupilDto ToDto(NpdPupil pupil, IEnumerable<NpdPupilRecord> records)
    {
        JsonObject document = new()
        {
            ["id"] = pupil.PupilMatchingRef,
            ["PupilMatchingRef"] = pupil.PupilMatchingRef,
            ["UPN"] = pupil.Upn,
            ["LA"] = pupil.LaCode,
            ["Estab"] = pupil.EstablishmentNumber,
            ["URN"] = pupil.Urn,
            ["Surname"] = pupil.Surname,
            ["Forename"] = pupil.Forename,
            ["Middlenames"] = pupil.MiddleNames,
            ["Sex"] = pupil.Sex,
            ["DOB"] = FormatDate(pupil.Dob),
            ["ConcatenatedName"] = ConcatenateName(pupil.Forename, pupil.MiddleNames, pupil.Surname)
        };

        AddDatasets(document, records, r => _npdDatasetFields[r.Dataset], r => r.AcademicYear, r => r.Data);

        return Deserialize<NationalPupilDto>(document);
    }

    public static PupilPremiumPupilDto ToDto(PostgresPupilPremiumPupil pupil)
    {
        JsonObject document = new()
        {
            ["id"] = pupil.PupilMatchingRef,
            ["PupilMatchingRef"] = pupil.PupilMatchingRef,
            ["UPN"] = pupil.Upn,
            ["LA"] = pupil.LaCode,
            ["Estab"] = pupil.EstablishmentNumber,
            ["URN"] = pupil.Urn,
            ["Surname"] = pupil.Surname,
            ["Forename"] = pupil.Forename,
            ["Middlenames"] = pupil.MiddleNames,
            ["Sex"] = pupil.Sex,
            ["DOB"] = FormatDate(pupil.Dob),
            ["Source_flag"] = pupil.SourceFlag,
            ["ConcatenatedName"] = ConcatenateName(pupil.Forename, pupil.MiddleNames, pupil.Surname),
            [PupilPremiumField] = ParseRows(pupil.Data)
        };

        return Deserialize<PupilPremiumPupilDto>(document);
    }

    public static FurtherEducationPupilDto ToDto(FurtherEducationLearner learner, IEnumerable<FurtherEducationLearnerRecord> records)
    {
        JsonObject document = new()
        {
            ["id"] = learner.Uln,
            ["ULN"] = learner.Uln,
            ["Surname"] = learner.Surname,
            ["Forename"] = learner.Forename,
            ["Sex"] = learner.Sex,
            ["DOB"] = FormatDate(learner.Dob),
            ["ConcatenatedName"] = ConcatenateName(learner.Forename, learner.Surname)
        };

        AddDatasets(document, records, r => _furtherEducationDatasetFields[r.Dataset], r => r.AcademicYear, r => r.Data);

        return Deserialize<FurtherEducationPupilDto>(document);
    }

    private static void AddDatasets<TRecord>(
        JsonObject document,
        IEnumerable<TRecord> records,
        Func<TRecord, string> field,
        Func<TRecord, string> academicYear,
        Func<TRecord, string> data)
    {
        foreach (IGrouping<string, TRecord> dataset in records.GroupBy(field))
        {
            JsonArray rows = [];

            foreach (TRecord record in dataset.OrderBy(academicYear, StringComparer.Ordinal))
            {
                foreach (JsonNode? row in ParseRows(data(record)))
                {
                    rows.Add(row?.DeepClone());
                }
            }

            document[dataset.Key] = rows;
        }
    }

    private static JsonArray ParseRows(string data) => JsonNode.Parse(data)?.AsArray() ?? [];

    // As the old pipeline's DOB, and the dates in each row's data
    private static string? FormatDate(DateOnly? date) =>
        date is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00.000Z" : null;

    // The old pipeline's concat_ws(' ', ...), which skips nulls
    private static string ConcatenateName(params string?[] names) => string.Join(' ', names.Where(n => n is not null));

    // Read as the Cosmos DB SDK reads a document, so values (e.g. dates in string fields) convert the same way.
    private static TDto Deserialize<TDto>(JsonObject document)
    {
        using StringReader stringReader = new(document.ToJsonString());
        using JsonTextReader reader = new(stringReader);

        return _serializer.Deserialize<TDto>(reader)
            ?? throw new InvalidOperationException($"The document couldn't be read as a {typeof(TDto).Name}.");
    }
}
