using System.Text.Json;
using DfE.GIAP.Core.Common;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Verification;

/// <summary>
/// Writes where the new pipeline is with a zip, from <c>ingest_files</c>, as JSON. The verification workflow polls it
/// after uploading a zip, until the zip has <c>Succeeded</c> or <c>Failed</c>.
/// </summary>
public static class IngestStatusCommand
{
    /// <summary>
    /// The status of a zip the new pipeline hasn't found yet.
    /// </summary>
    public const string NotFoundStatus = "NotFound";

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<int> RunAsync(string path, IConfiguration configuration, TextWriter output, CancellationToken cancellationToken = default)
    {
        ServiceCollection services = new();
        services.AddGiapDbContext(CompareCommand.GetRequired(configuration.GetConnectionString(GiapDbContext.ConnectionName), $"ConnectionStrings:{GiapDbContext.ConnectionName}"));
        await using ServiceProvider serviceProvider = services.BuildServiceProvider();
        await using GiapDbContext dbContext = await serviceProvider.GetRequiredService<IDbContextFactory<GiapDbContext>>().CreateDbContextAsync(cancellationToken);

        IngestFile? file = await dbContext.IngestFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Path == path, cancellationToken);

        IngestStatus status = file is null
            ? new IngestStatus(path, NotFoundStatus, null, 0, null, null)
            : new IngestStatus(file.Path, file.Status.ToString(), file.Error, file.Attempts, file.FirstSeenAt, file.LastProcessedAt);

        await output.WriteLineAsync(JsonSerializer.Serialize(status, _jsonOptions));
        return CompareCommand.CleanExitCode;
    }

    private sealed record IngestStatus(
        string Path,
        string Status,
        string? Error,
        int Attempts,
        DateTime? FirstSeenAt,
        DateTime? LastProcessedAt);
}
