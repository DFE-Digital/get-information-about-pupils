using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Downloads.Application.Models;
using DfE.GIAP.Core.Downloads.Application.Repositories;
using DfE.GIAP.Core.Downloads.Infrastructure.DataTransferObjects;
using Microsoft.EntityFrameworkCore;

namespace DfE.GIAP.Core.Downloads.Infrastructure.Repositories;

internal sealed class PostgresFurtherEducationReadOnlyRepository : IFurtherEducationReadOnlyRepository
{
    private readonly GiapDbContext _dbContext;
    private readonly IMapper<FurtherEducationPupilDto, FurtherEducationPupil> _dtoToEntityMapper;

    public PostgresFurtherEducationReadOnlyRepository(
        GiapDbContext dbContext,
        IMapper<FurtherEducationPupilDto, FurtherEducationPupil> dtoToEntityMapper)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(dtoToEntityMapper);
        _dbContext = dbContext;
        _dtoToEntityMapper = dtoToEntityMapper;
    }

    public async Task<IEnumerable<FurtherEducationPupil>> GetPupilsByIdsAsync(IEnumerable<string> pupilIds)
    {
        ArgumentNullException.ThrowIfNull(pupilIds);

        string[] ulns = [.. pupilIds.Distinct()];
        if (ulns.Length == 0)
        {
            return [];
        }

        List<FurtherEducationLearner> learners = await _dbContext.FurtherEducationLearners
            .AsNoTracking()
            .Where(l => ulns.Contains(l.Uln))
            .OrderBy(l => l.Uln)
            .ToListAsync();

        ILookup<string, FurtherEducationLearnerRecord> records = (await _dbContext.FurtherEducationLearnerRecords
            .AsNoTracking()
            .Where(r => ulns.Contains(r.Uln))
            .ToListAsync())
            .ToLookup(r => r.Uln);

        return [.. learners.Select(l => _dtoToEntityMapper.Map(PostgresPupilDocuments.ToDto(l, records[l.Uln])))];
    }
}
