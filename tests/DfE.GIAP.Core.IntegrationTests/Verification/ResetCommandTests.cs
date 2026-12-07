using System.IO.Compression;
using System.Text;
using Azure.Storage.Blobs;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Ingest;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.SharedTests.Postgres;
using DfE.GIAP.Verification;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DfE.GIAP.Core.IntegrationTests.Verification;

/// <summary>
/// Deletes what the new pipeline holds for the manifest's zips, so they can be replayed from a clean slate.
/// </summary>
[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class ResetCommandTests(GiapPostgresFixture postgres, AzuriteFixture azurite) : IClassFixture<AzuriteFixture>, IAsyncLifetime
{
    private const string ManifestZip = "ks2/NPD_KS2_2025_U.zip";
    private const string OtherZip = "ks1/NPD_KS1_2021_F.zip";

    private BlobServiceClient Blobs => new(azurite.ConnectionString);

    public async Task InitializeAsync()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            await dbContext.IngestRejectedRows.ExecuteDeleteAsync();
            await dbContext.IngestRuns.ExecuteDeleteAsync();
            await dbContext.IngestFiles.ExecuteDeleteAsync();
            await dbContext.NpdPupilRecords.ExecuteDeleteAsync();
            await dbContext.NpdPupils.ExecuteDeleteAsync();
            await dbContext.PupilPremiumPupils.ExecuteDeleteAsync();
            await dbContext.FurtherEducationLearnerRecords.ExecuteDeleteAsync();
            await dbContext.FurtherEducationLearners.ExecuteDeleteAsync();
        }

        foreach (string name in new[] { "verification", IngestStorage.ContainerName, PreparedDownloadPublisher.ContainerName })
        {
            await Blobs.GetBlobContainerClient(name).DeleteIfExistsAsync();
            await Blobs.GetBlobContainerClient(name).CreateAsync();
        }

        BlobContainerClient files = Blobs.GetBlobContainerClient("verification");
        await files.GetBlobClient("files/manifest.json").UploadAsync(BinaryData.FromString(
            $$"""
            { "files": [ { "source": "ks2/processed/NPD_KS2_2025_U.zip", "target": "{{ManifestZip}}" } ] }
            """));
        await files.GetBlobClient($"files/{ManifestZip}").UploadAsync(Zip("NPD_KS2_2025_U_KtS.txt", "PupilMatchingRef\nAB00000000001\n"));
        await files.GetBlobClient("files/collisions.json").UploadAsync(BinaryData.FromString(
            """{ "pupil-noskill": ["COLLIDES0001"], "further-education": ["1234567899"] }"""));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RunAsync_DeletesWhatTheManifestReplaces_AndKeepsTheRest()
    {
        await SeedAsync();

        StringWriter output = new();
        StringWriter log = new();
        int exitCode = await ResetCommand.RunAsync(dryRun: false, Configuration(allowReset: true), output, log);

        Assert.True(exitCode == CompareCommand.CleanExitCode, output.ToString() + log);

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        // A pupil with a KS2 2024/2025 record goes, with their other records; a collision goes; the rest stay
        Assert.Equal(["KEPT00000001"], await dbContext.NpdPupils.Select(p => p.PupilMatchingRef).ToListAsync());
        Assert.Equal(
            [("KEPT00000001", NpdDataset.Ks1), ("KEPT00000001", NpdDataset.Ks2)],
            (await dbContext.NpdPupilRecords.ToListAsync()).Select(r => (r.PupilMatchingRef, r.Dataset)).Order());
        Assert.Empty(await dbContext.PupilPremiumPupils.ToListAsync());
        Assert.Empty(await dbContext.FurtherEducationLearnerRecords.ToListAsync());
        Assert.Empty(await dbContext.FurtherEducationLearners.ToListAsync());
        Assert.Equal([OtherZip], await dbContext.IngestFiles.Select(f => f.Path).ToListAsync());
        Assert.Equal([OtherZip], await dbContext.IngestRuns.Select(r => r.FilePath).ToListAsync());
        Assert.Single(await dbContext.IngestRejectedRows.ToListAsync());

        Assert.Equal(
            ["ks1/processed/NPD_KS1_2021_F.20261120T101500Z.zip", "ks2/processed/NPD_KS2_2025_U_2.zip"],
            await ListBlobsAsync(IngestStorage.ContainerName));
        Assert.Empty(await ListBlobsAsync(PreparedDownloadPublisher.ContainerName));

        Assert.Contains("| NPD pupils | 2 |", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("| Zips in the ingest container | 2 |", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_DryRun_DeletesNothing()
    {
        await SeedAsync();

        StringWriter output = new();
        int exitCode = await ResetCommand.RunAsync(dryRun: true, Configuration(allowReset: true), output, new StringWriter());

        Assert.Equal(CompareCommand.CleanExitCode, exitCode);
        Assert.Contains("| Would delete | |", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("| NPD pupils | 2 |", output.ToString(), StringComparison.Ordinal);

        await using GiapDbContext dbContext = postgres.CreateDbContext();
        Assert.Equal(3, await dbContext.NpdPupils.CountAsync());
        Assert.Equal(2, await dbContext.IngestFiles.CountAsync());
        Assert.Equal(4, (await ListBlobsAsync(IngestStorage.ContainerName)).Count);
        Assert.Single(await ListBlobsAsync(PreparedDownloadPublisher.ContainerName));
    }

    [Fact]
    public async Task RunAsync_NotAllowed_Refuses()
    {
        await SeedAsync();

        StringWriter log = new();
        int exitCode = await ResetCommand.RunAsync(dryRun: false, Configuration(allowReset: false), new StringWriter(), log);

        Assert.Equal(CompareCommand.ErrorExitCode, exitCode);
        Assert.Contains("Verification:AllowReset", log.ToString(), StringComparison.Ordinal);
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        Assert.Equal(3, await dbContext.NpdPupils.CountAsync());
    }

    [Fact]
    public async Task RunAsync_NoCollisionsFile_Refuses()
    {
        await Blobs.GetBlobContainerClient("verification").GetBlobClient("files/collisions.json").DeleteAsync();

        StringWriter log = new();
        int exitCode = await ResetCommand.RunAsync(dryRun: false, Configuration(allowReset: true), new StringWriter(), log);

        Assert.Equal(CompareCommand.ErrorExitCode, exitCode);
        Assert.Contains("Run check-collisions first", log.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_PipelineBusy_Refuses()
    {
        await SeedAsync();
        await Blobs.GetBlobContainerClient(IngestStorage.ContainerName).GetBlobClient("ks4/upload/NPD_KS4_2019_F.zip").UploadAsync(BinaryData.FromString("zip"));

        StringWriter log = new();
        int exitCode = await ResetCommand.RunAsync(dryRun: false, Configuration(allowReset: true), new StringWriter(), log);

        Assert.Equal(CompareCommand.ErrorExitCode, exitCode);
        Assert.Contains("ks4/upload/NPD_KS4_2019_F.zip", log.ToString(), StringComparison.Ordinal);
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        Assert.Equal(3, await dbContext.NpdPupils.CountAsync());
    }

    private async Task SeedAsync()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            dbContext.NpdPupils.AddRange(NpdPupil("REPLAYED0001"), NpdPupil("KEPT00000001"), NpdPupil("COLLIDES0001"));
            dbContext.NpdPupilRecords.AddRange(
                NpdRecord("REPLAYED0001", NpdDataset.Ks2, "2024/2025"),
                NpdRecord("REPLAYED0001", NpdDataset.Ks1, "2020/2021"),
                NpdRecord("KEPT00000001", NpdDataset.Ks1, "2020/2021"),
                // The same dataset in another year
                NpdRecord("KEPT00000001", NpdDataset.Ks2, "2023/2024"),
                NpdRecord("COLLIDES0001", NpdDataset.Ks4, "2018/2019"));
            dbContext.PupilPremiumPupils.Add(new PupilPremiumPupil
            {
                PupilMatchingRef = "PREMIUM00001",
                Upn = null,
                LaCode = null,
                EstablishmentNumber = null,
                Urn = null,
                Surname = null,
                Forename = null,
                MiddleNames = null,
                Sex = null,
                Dob = null,
                SourceFlag = null,
                Data = "[]"
            });
            dbContext.FurtherEducationLearners.Add(new FurtherEducationLearner { Uln = "9876543210", Surname = null, Forename = null, Sex = null, Dob = null });
            dbContext.FurtherEducationLearnerRecords.Add(new FurtherEducationLearnerRecord
            {
                Uln = "9876543210",
                Dataset = FurtherEducationDataset.PupilPremium,
                AcademicYear = "2024/2025",
                Surname = null,
                Forename = null,
                Sex = null,
                Dob = null,
                Data = "[]"
            });

            foreach (string path in new[] { ManifestZip, OtherZip })
            {
                IngestRun run = new()
                {
                    Id = Guid.NewGuid(),
                    FilePath = path,
                    Attempt = 1,
                    DataFileName = "data.txt",
                    Status = IngestRunStatus.Succeeded,
                    StartedAt = DateTime.UtcNow
                };
                dbContext.IngestFiles.Add(new IngestFile
                {
                    Path = path,
                    BlobName = path,
                    Status = IngestFileStatus.Succeeded,
                    Attempts = 1,
                    FirstSeenAt = DateTime.UtcNow
                });
                dbContext.IngestRuns.Add(run);
                dbContext.IngestRejectedRows.Add(new IngestRejectedRow { RunId = run.Id, RowNumber = 2, Data = "{}", Reasons = ["Rejected"] });
            }

            await dbContext.SaveChangesAsync();
        }

        BlobContainerClient ingest = Blobs.GetBlobContainerClient(IngestStorage.ContainerName);
        foreach (string name in new[]
        {
            "ks2/processed/NPD_KS2_2025_U.20261120T101500Z.zip",
            "ks2/error/NPD_KS2_2025_U.20261121T101500Z.zip",
            // A different zip whose name starts the same
            "ks2/processed/NPD_KS2_2025_U_2.zip",
            "ks1/processed/NPD_KS1_2021_F.20261120T101500Z.zip"
        })
        {
            await ingest.GetBlobClient(name).UploadAsync(BinaryData.FromString("zip"));
        }

        await Blobs.GetBlobContainerClient(PreparedDownloadPublisher.ContainerName).GetBlobClient("LA/201/ks2_2025.csv").UploadAsync(BinaryData.FromString("UPN\n"));
    }

    private static NpdPupil NpdPupil(string pupilMatchingRef) => new()
    {
        PupilMatchingRef = pupilMatchingRef,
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

    private static NpdPupilRecord NpdRecord(string pupilMatchingRef, NpdDataset dataset, string academicYear) => new()
    {
        PupilMatchingRef = pupilMatchingRef,
        Dataset = dataset,
        AcademicYear = academicYear,
        IngestVersion = IngestVersion.Final,
        Upn = null,
        LaCode = null,
        EstablishmentNumber = null,
        Urn = null,
        Surname = null,
        Forename = null,
        MiddleNames = null,
        Sex = null,
        Dob = null,
        Data = "[]"
    };

    private async Task<List<string>> ListBlobsAsync(string containerName)
    {
        List<string> names = [];
        await foreach (Azure.Storage.Blobs.Models.BlobItem blob in Blobs.GetBlobContainerClient(containerName).GetBlobsAsync())
        {
            names.Add(blob.Name);
        }

        return names;
    }

    private static BinaryData Zip(string name, string content)
    {
        using MemoryStream zip = new();
        using (ZipArchive archive = new(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using Stream entry = archive.CreateEntry(name).Open();
            entry.Write(Encoding.UTF8.GetBytes(content));
        }

        return BinaryData.FromBytes(zip.ToArray());
    }

    private IConfiguration Configuration(bool allowReset) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{GiapDbContext.ConnectionName}"] = postgres.ConnectionString,
                [$"ConnectionStrings:{IngestStorage.ConnectionName}"] = azurite.ConnectionString,
                [ResetCommand.AllowResetConfigurationKey] = allowReset ? "true" : "false"
            })
            .Build();
}
