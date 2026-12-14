using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Downloads.Application.Models;
using DfE.GIAP.Core.Downloads.Application.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.DataTransferObjects;
using Microsoft.EntityFrameworkCore;

namespace DfE.GIAP.Core.Downloads.Infrastructure.Repositories;

internal sealed class PostgresNationalPupilReadOnlyRepository : INationalPupilReadOnlyRepository
{
    private readonly GiapDbContext _dbContext;
    private readonly IMapper<NationalPupilDto, NationalPupil> _dtoToEntityMapper;

    public PostgresNationalPupilReadOnlyRepository(GiapDbContext dbContext, IMapper<NationalPupilDto, NationalPupil> dtoToEntityMapper)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(dtoToEntityMapper);
        _dbContext = dbContext;
        _dtoToEntityMapper = dtoToEntityMapper;
    }

    public async Task<IEnumerable<NationalPupil>> GetPupilsByIdsAsync(IEnumerable<string> pupilIds)
    {
        ArgumentNullException.ThrowIfNull(pupilIds);

        string[] upns = [.. pupilIds.Distinct()];
        if (upns.Length == 0)
        {
            return [];
        }

        // UPNs aren't unique, so this can give more than one pupil for a UPN, as Cosmos DB does
        List<NpdPupil> pupils = await _dbContext.NpdPupils
            .AsNoTracking()
            .Where(p => p.Upn != null && upns.Contains(p.Upn))
            .OrderBy(p => p.Upn)
            .ThenBy(p => p.PupilMatchingRef)
            .ToListAsync();

        string[] pupilMatchingRefs = [.. pupils.Select(p => p.PupilMatchingRef)];

        ILookup<string, NpdPupilRecord> records = (await _dbContext.NpdPupilRecords
            .AsNoTracking()
            .Where(r => pupilMatchingRefs.Contains(r.PupilMatchingRef))
            .ToListAsync())
            .ToLookup(r => r.PupilMatchingRef);

        return [.. pupils.Select(p => _dtoToEntityMapper.Map(PostgresPupilDocuments.ToDto(p, records[p.PupilMatchingRef])))];
    }
}
