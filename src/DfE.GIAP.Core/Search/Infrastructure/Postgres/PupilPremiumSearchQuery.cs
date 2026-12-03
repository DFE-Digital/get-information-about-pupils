using DfE.GIAP.Core.Common.Application.ValueObjects;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Mappings;
using DfE.GIAP.Core.Search.Application.Models.Search.Facets;
using DfE.GIAP.Core.Search.Application.Postgres;
using DfE.GIAP.Core.Search.Application.UseCases.PupilPremium.Models;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace DfE.GIAP.Core.Search.Infrastructure.Postgres;

internal sealed class PupilPremiumSearchQuery : ILearnerSearchQuery<PupilPremiumLearners>
{
    private readonly GiapDbContext _dbContext;

    public PupilPremiumSearchQuery(GiapDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<LearnerNameSearchResult<PupilPremiumLearners>> SearchByNameAsync(
        LearnerNameSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        (List<LearnerSearchRow> rows, IReadOnlyDictionary<LearnerFacet, IReadOnlyList<FacetResult>> facets) =
            await Rows().SearchByNameAsync(search, cancellationToken);

        return new LearnerNameSearchResult<PupilPremiumLearners>(ToLearners(rows), facets);
    }

    public async Task<PupilPremiumLearners> SearchByIdentifierAsync(
        LearnerIdentifierSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        return ToLearners(await Rows().SearchByIdentifierAsync(search, cancellationToken));
    }

    private IQueryable<LearnerSearchRow> Rows() =>
        _dbContext.PupilPremiumPupils
            .AsNoTracking()
            .Select(p => new LearnerSearchRow
            {
                Key = p.PupilMatchingRef,
                Identifier = p.Upn,
                Forename = p.Forename,
                MiddleNames = p.MiddleNames,
                Surname = p.Surname,
                Sex = p.Sex,
                Dob = p.Dob,
                LaCode = p.LaCode,
                NameSearchVector = EF.Property<NpgsqlTsVector>(p, MappingExtensions.NameSearchVectorProperty),
                ForenameParts = EF.Property<string[]>(p, MappingExtensions.ForenamePartsProperty),
                MiddleNameParts = EF.Property<string[]>(p, MappingExtensions.MiddleNamePartsProperty),
                SurnameParts = EF.Property<string[]>(p, MappingExtensions.SurnamePartsProperty)
            });

    // Like the Azure Search mapper, leaves out learners missing anything the results need.
    private static PupilPremiumLearners ToLearners(IEnumerable<LearnerSearchRow> rows) =>
        new(rows.Select(ToLearner).OfType<PupilPremiumLearner>());

    private static PupilPremiumLearner? ToLearner(LearnerSearchRow row)
    {
        if (string.IsNullOrEmpty(row.Identifier)
            || string.IsNullOrEmpty(row.Forename)
            || string.IsNullOrEmpty(row.Surname)
            || row.Dob is not DateOnly dob
            || row.LaCode is not int laCode)
        {
            return null;
        }

        try
        {
            return new PupilPremiumLearner(
                new UniquePupilNumber(row.Identifier),
                new LearnerName(row.Forename, row.MiddleNames, row.Surname),
                new LearnerCharacteristics(dob.ToDateTime(TimeOnly.MinValue), new Sex(row.Sex)),
                new LocalAuthorityCode(laCode));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
