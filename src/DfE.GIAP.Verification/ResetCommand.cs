using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using DfE.GIAP.Core.Common;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Ingest;
using DfE.GIAP.Core.PupilData;
using DfE.GIAP.Verification.Anonymisation;
using DfE.GIAP.Verification.Sources;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DfE.GIAP.Verification;

/// <summary>
/// Deletes what the new pipeline holds for the zips in the manifest, so the verification workflow can replay them
/// from a clean slate. The old pipeline is reset to match by the <c>giapVerificationReset</c> notebook.
/// </summary>
/// <remarks>
/// It deletes:
/// <list type="bullet">
/// <item>every NPD pupil with a record in a dataset and academic year of the manifest's data files, or whose PMR is
/// in <c>files/collisions.json</c>, with all their records;</item>
/// <item>every pupil premium pupil and FE learner, as the old pipeline wipes them on every run;</item>
/// <item>the manifest zips' <c>ingest_files</c>, <c>ingest_runs</c> and <c>ingest_rejected_rows</c>, then the zips
/// themselves from the <c>ingest</c> container;</item>
/// <item>everything in the <c>downloads</c> container.</item>
/// </list>
/// The database is reset in one transaction, before the blobs. Every step can be run again, so if it fails part way
/// through, running it again finishes the job.
/// </remarks>
public static class ResetCommand
{
    public const string AllowResetConfigurationKey = "Verification:AllowReset";

    private const string ResetPupilsTable = "reset_npd_pupils";

    public static async Task<int> RunAsync(bool dryRun, IConfiguration configuration, TextWriter output, TextWriter log, CancellationToken cancellationToken = default)
    {
        if (!configuration.GetValue<bool>(AllowResetConfigurationKey))
        {
            await log.WriteLineAsync($"Refusing to reset: {AllowResetConfigurationKey} isn't true. It's only set in the test environment.");
            return CompareCommand.ErrorExitCode;
        }

        string ingestStorageConnectionString = CompareCommand.GetRequired(configuration.GetConnectionString(IngestStorage.ConnectionName), $"ConnectionStrings:{IngestStorage.ConnectionName}");
        BlobServiceClient blobService = new(ingestStorageConnectionString);
        BlobContainerClient files = blobService.GetBlobContainerClient(AnonymisationStorage.DestinationContainerName);
        BlobContainerClient ingest = blobService.GetBlobContainerClient(IngestStorage.ContainerName);
        BlobContainerClient downloads = blobService.GetBlobContainerClient(PreparedDownloadPublisher.ContainerName);

        AnonymisationManifest manifest = AnonymisationManifest.Parse(
            (await files.GetBlobClient($"{AnonymisationStorage.FilesFolder}/{AnonymisationManifest.FileName}").DownloadContentAsync(cancellationToken)).Value.Content.ToString());

        BlobClient collisionsBlob = files.GetBlobClient($"{AnonymisationStorage.FilesFolder}/{CheckCollisionsCommand.CollisionsFileName}");
        if (!await collisionsBlob.ExistsAsync(cancellationToken))
        {
            await log.WriteLineAsync($"Refusing to reset: there's no {AnonymisationStorage.FilesFolder}/{CheckCollisionsCommand.CollisionsFileName}. Run check-collisions first.");
            return CompareCommand.ErrorExitCode;
        }

        Dictionary<string, string[]> collisions = JsonSerializer.Deserialize<Dictionary<string, string[]>>(
            (await collisionsBlob.DownloadContentAsync(cancellationToken)).Value.Content.ToString()) ?? [];

        HashSet<(NpdDataset Dataset, string AcademicYear)> npdScopes = [];
        foreach (ManifestFile file in manifest.Files)
        {
            await log.WriteLineAsync($"Reading the data file names in {file.Target}…");
            await ReadNpdScopesAsync(files.GetBlobClient($"{AnonymisationStorage.FilesFolder}/{file.Target}"), npdScopes, cancellationToken);
        }

        ServiceCollection services = new();
        services.AddGiapDbContext(CompareCommand.GetRequired(configuration.GetConnectionString(GiapDbContext.ConnectionName), $"ConnectionStrings:{GiapDbContext.ConnectionName}"));
        await using ServiceProvider serviceProvider = services.BuildServiceProvider();
        await using GiapDbContext dbContext = await serviceProvider.GetRequiredService<IDbContextFactory<GiapDbContext>>().CreateDbContextAsync(cancellationToken);

        string[] busy = await FindBusyFilesAsync(dbContext, new IngestStorage(ingest, TimeProvider.System), cancellationToken);
        if (busy.Length > 0)
        {
            await log.WriteLineAsync($"Refusing to reset while the new pipeline is busy with: {string.Join(", ", busy)}.");
            return CompareCommand.ErrorExitCode;
        }

        string[] filePaths = [.. manifest.Files.Select(f => f.Target)];
        collisions.TryGetValue(RecordContainer.NationalPupilDatabase.Name, out string[]? collidingPupils);

        List<(string What, int Count)> deleted = await ResetDatabaseAsync(dbContext, npdScopes, collidingPupils ?? [], filePaths, dryRun, cancellationToken);

        deleted.Add(("Zips in the ingest container", await DeleteBlobsAsync(ingest, await FindZipsAsync(ingest, manifest, cancellationToken), dryRun, cancellationToken)));
        deleted.Add(("Files in the downloads container", await DeleteBlobsAsync(downloads, await ListBlobsAsync(downloads, cancellationToken), dryRun, cancellationToken)));

        await output.WriteLineAsync(dryRun ? "| Would delete | |" : "| Deleted | |");
        await output.WriteLineAsync("| --- | --: |");
        foreach ((string what, int count) in deleted)
        {
            await output.WriteLineAsync($"| {what} | {count:N0} |");
        }

        return CompareCommand.CleanExitCode;
    }

    private static async Task ReadNpdScopesAsync(BlobClient blob, HashSet<(NpdDataset, string)> scopes, CancellationToken cancellationToken)
    {
        await using Stream zip = await blob.OpenReadAsync(cancellationToken: cancellationToken);
        using ZipArchive archive = new(zip, ZipArchiveMode.Read);

        foreach (ZipArchiveEntry entry in archive.Entries.Where(IngestFileProcessor.IsDataFile))
        {
            if (DataFileScope.TryParse(entry.Name) is { } attributes
                && NpdDatasetDefinition.All.TryGetValue(attributes.Dataset, out NpdDatasetDefinition? definition))
            {
                scopes.Add((definition.Dataset, attributes.AcademicYear));
            }
        }
    }

    private static async Task<string[]> FindBusyFilesAsync(GiapDbContext dbContext, IngestStorage ingestStorage, CancellationToken cancellationToken)
    {
        List<string> processing = await dbContext.IngestFiles
            .Where(f => f.Status == IngestFileStatus.Pending || f.Status == IngestFileStatus.Processing)
            .Select(f => f.Path)
            .ToListAsync(cancellationToken);

        IReadOnlyList<IngestUpload> uploads = await ingestStorage.ListUploadsAsync(cancellationToken);

        return [.. processing.Concat(uploads.Select(u => u.BlobName)).Distinct().Order(StringComparer.Ordinal)];
    }

    private static async Task<List<(string, int)>> ResetDatabaseAsync(
        GiapDbContext dbContext,
        IReadOnlySet<(NpdDataset Dataset, string AcademicYear)> npdScopes,
        string[] collidingPupils,
        string[] filePaths,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        string[] datasets = [.. npdScopes.Select(s => s.Dataset.ToString())];
        string[] academicYears = [.. npdScopes.Select(s => s.AcademicYear)];

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        // The pupils are found first, as deleting their records would lose which pupils they were
        await dbContext.Database.ExecuteSqlRawAsync(
            $"CREATE TEMPORARY TABLE {ResetPupilsTable} (pupil_matching_ref text PRIMARY KEY) ON COMMIT DROP",
            cancellationToken);
        await dbContext.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO reset_npd_pupils
            SELECT DISTINCT r.pupil_matching_ref
            FROM npd_pupil_records r
            JOIN unnest({datasets}, {academicYears}) AS s (dataset, academic_year)
                ON r.dataset = s.dataset AND r.academic_year = s.academic_year
            UNION
            SELECT unnest({collidingPupils})
            """,
            cancellationToken);

        List<(string, int)> deleted =
        [
            ("NPD pupil records", await dbContext.Database.ExecuteSqlRawAsync(
                $"DELETE FROM npd_pupil_records r USING {ResetPupilsTable} d WHERE r.pupil_matching_ref = d.pupil_matching_ref",
                cancellationToken)),
            ("NPD pupils", await dbContext.Database.ExecuteSqlRawAsync(
                $"DELETE FROM npd_pupils p USING {ResetPupilsTable} d WHERE p.pupil_matching_ref = d.pupil_matching_ref",
                cancellationToken)),
            ("Pupil premium pupils", await dbContext.PupilPremiumPupils.ExecuteDeleteAsync(cancellationToken)),
            ("FE learner records", await dbContext.FurtherEducationLearnerRecords.ExecuteDeleteAsync(cancellationToken)),
            ("FE learners", await dbContext.FurtherEducationLearners.ExecuteDeleteAsync(cancellationToken)),
            ("Ingest rejected rows", await dbContext.IngestRejectedRows
                .Where(r => dbContext.IngestRuns.Any(run => run.Id == r.RunId && filePaths.Contains(run.FilePath)))
                .ExecuteDeleteAsync(cancellationToken)),
            ("Ingest runs", await dbContext.IngestRuns.Where(r => filePaths.Contains(r.FilePath)).ExecuteDeleteAsync(cancellationToken)),
            ("Ingest files", await dbContext.IngestFiles.Where(f => filePaths.Contains(f.Path)).ExecuteDeleteAsync(cancellationToken))
        ];

        if (dryRun)
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        else
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return deleted;
    }

    /// <summary>
    /// Finds every copy of the manifest's zips in the <c>ingest</c> container: in <c>upload/</c>, and in
    /// <c>processed/</c> and <c>error/</c> with the time they were moved in their names.
    /// </summary>
    private static async Task<List<string>> FindZipsAsync(BlobContainerClient ingest, AnonymisationManifest manifest, CancellationToken cancellationToken)
    {
        List<string> blobNames = [];

        foreach (ManifestFile file in manifest.Files)
        {
            (IngestFolder folder, string zipName) = IngestFolder.ParseFilePath(file.Target);
            string stem = Path.GetFileNameWithoutExtension(zipName);
            Regex copy = new($"^{Regex.Escape(stem)}(\\.\\d{{8}}T\\d{{6}}Z)?{Regex.Escape(Path.GetExtension(zipName))}$");

            foreach (string subfolder in new[] { IngestFolder.UploadFolderName, IngestFolder.ProcessedFolderName, IngestFolder.ErrorFolderName })
            {
                string prefix = $"{folder.Name}/{subfolder}/";
                await foreach (BlobItem blob in ingest.GetBlobsAsync(prefix: prefix + stem, cancellationToken: cancellationToken))
                {
                    if (copy.IsMatch(blob.Name[prefix.Length..]))
                    {
                        blobNames.Add(blob.Name);
                    }
                }
            }
        }

        return blobNames;
    }

    private static async Task<List<string>> ListBlobsAsync(BlobContainerClient container, CancellationToken cancellationToken)
    {
        List<string> blobNames = [];

        if (await container.ExistsAsync(cancellationToken))
        {
            await foreach (BlobItem blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
            {
                blobNames.Add(blob.Name);
            }
        }

        return blobNames;
    }

    private static async Task<int> DeleteBlobsAsync(BlobContainerClient container, IReadOnlyCollection<string> blobNames, bool dryRun, CancellationToken cancellationToken)
    {
        if (!dryRun)
        {
            foreach (string blobName in blobNames)
            {
                await container.GetBlobClient(blobName).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
            }
        }

        return blobNames.Count;
    }
}
