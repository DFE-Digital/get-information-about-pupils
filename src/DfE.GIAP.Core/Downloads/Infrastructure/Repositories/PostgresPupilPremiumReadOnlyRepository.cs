using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Downloads.Application.Models;
using DfE.GIAP.Core.Downloads.Application.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.DataTransferObjects;
using Microsoft.EntityFrameworkCore;
using PostgresPupilPremiumPupil = DfE.GIAP.Core.Common.Infrastructure.Postgres.Models.PupilPremiumPupil;

namespace DfE.GIAP.Core.Downloads.Infrastructure.Repositories;

internal sealed class PostgresPupilPremiumReadOnlyRepository : IPupilPremiumReadOnlyRepository
{
    private readonly GiapDbContext _dbContext;
    private readonly IMapper<PupilPremiumPupilDto, PupilPremiumPupil> _dtoToEntityMapper;

    public PostgresPupilPremiumReadOnlyRepository(GiapDbContext dbContext, IMapper<PupilPremiumPupilDto, PupilPremiumPupil> dtoToEntityMapper)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(dtoToEntityMapper);
        _dbContext = dbContext;
        _dtoToEntityMapper = dtoToEntityMapper;
    }

    public async Task<IEnumerable<PupilPremiumPupil>> GetPupilsByIdsAsync(IEnumerable<string> pupilIds)
    {
        ArgumentNullException.ThrowIfNull(pupilIds);

        string[] upns = [.. pupilIds.Distinct()];
        if (upns.Length == 0)
        {
            return [];
        }

        // UPNs aren't unique, so this can give more than one pupil for a UPN, as Cosmos DB does
        List<PostgresPupilPremiumPupil> pupils = await _dbContext.PupilPremiumPupils
            .AsNoTracking()
            .Where(p => p.Upn != null && upns.Contains(p.Upn))
            .OrderBy(p => p.Upn)
            .ThenBy(p => p.PupilMatchingRef)
            .ToListAsync();

        return [.. pupils.Select(p => _dtoToEntityMapper.Map(PostgresPupilDocuments.ToDto(p)))];
    }
}
