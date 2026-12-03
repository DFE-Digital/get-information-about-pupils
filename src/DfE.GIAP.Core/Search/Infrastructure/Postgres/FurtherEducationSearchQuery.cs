using DfE.GIAP.Core.Common.Application.ValueObjects;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Mappings;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.FurtherEducation.Models;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace DfE.GIAP.Core.Search.Infrastructure.Postgres;

internal sealed class FurtherEducationSearchQuery : ILearnerSearchQuery<FurtherEducationLearners>
{
    private readonly GiapDbContext _dbContext;

    public FurtherEducationSearchQuery(GiapDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<LearnerNameSearchResult<FurtherEducationLearners>> SearchByNameAsync(
        LearnerNameSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        (List<LearnerSearchRow> rows, IReadOnlyDictionary<LearnerFacet, IReadOnlyList<FacetResult>> facets) =
            await Rows().SearchByNameAsync(search, cancellationToken);

        return new LearnerNameSearchResult<FurtherEducationLearners>(ToLearners(rows), facets);
    }

    public async Task<FurtherEducationLearners> SearchByIdentifierAsync(
        LearnerIdentifierSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        return ToLearners(await Rows().SearchByIdentifierAsync(search, cancellationToken));
    }

    private IQueryable<LearnerSearchRow> Rows() =>
        _dbContext.FurtherEducationLearners
            .AsNoTracking()
            .Select(l => new LearnerSearchRow
            {
                Key = l.Uln,
                Identifier = l.Uln,
                Forename = l.Forename,
                MiddleNames = null,
                Surname = l.Surname,
                Sex = l.Sex,
                Dob = l.Dob,
                LaCode = null,
                NameSearchVector = EF.Property<NpgsqlTsVector>(l, MappingExtensions.NameSearchVectorProperty),
                ForenameParts = EF.Property<string[]>(l, MappingExtensions.ForenamePartsProperty),
                MiddleNameParts = null,
                SurnameParts = EF.Property<string[]>(l, MappingExtensions.SurnamePartsProperty)
            });

    // Like the Azure Search mapper, leaves out learners missing anything the results need.
    private static FurtherEducationLearners ToLearners(IEnumerable<LearnerSearchRow> rows) =>
        new(rows.Select(ToLearner).OfType<FurtherEducationLearner>());

    private static FurtherEducationLearner? ToLearner(LearnerSearchRow row)
    {
        if (string.IsNullOrEmpty(row.Identifier)
            || string.IsNullOrEmpty(row.Forename)
            || string.IsNullOrEmpty(row.Surname)
            || row.Dob is not DateOnly dob)
        {
            return null;
        }

        try
        {
            return new FurtherEducationLearner(
                new FurtherEducationUniqueLearnerIdentifier(row.Identifier),
                new LearnerName(row.Forename, row.Surname),
                new LearnerCharacteristics(dob.ToDateTime(TimeOnly.MinValue), new Sex(row.Sex)));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
