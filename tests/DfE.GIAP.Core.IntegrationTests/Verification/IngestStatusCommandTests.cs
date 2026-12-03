using System.Text.Json;
using DfE.GIAP.Core.Common.Infrastructure.Postgres;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.IntegrationTests.TestHarness;
using DfE.GIAP.SharedTests.Postgres;
using DfE.GIAP.Verification;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace DfE.GIAP.Core.IntegrationTests.Verification;

/// <summary>
/// Writes a zip's status from <c>ingest_files</c>, for the verification workflow to poll.
/// </summary>
[Collection(PostgresIntegrationTestCollectionMarker.Name)]
public sealed class IngestStatusCommandTests(GiapPostgresFixture postgres) : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await using GiapDbContext dbContext = postgres.CreateDbContext();
        await dbContext.IngestRejectedRows.ExecuteDeleteAsync();
        await dbContext.IngestRuns.ExecuteDeleteAsync();
        await dbContext.IngestFiles.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RunAsync_TrackedZip_WritesItsStatus()
    {
        await using (GiapDbContext dbContext = postgres.CreateDbContext())
        {
            dbContext.IngestFiles.Add(new IngestFile
            {
                Path = "ks2/NPD_KS2_2025_U.zip",
                BlobName = "ks2/error/NPD_KS2_2025_U.zip",
                Status = IngestFileStatus.Failed,
                Error = "The zip has no data files.",
                Attempts = 1,
                FirstSeenAt = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc),
                LastProcessedAt = new DateTime(2026, 12, 3, 9, 1, 0, DateTimeKind.Utc)
            });
            await dbContext.SaveChangesAsync();
        }

        StringWriter output = new();
        int exitCode = await IngestStatusCommand.RunAsync("ks2/NPD_KS2_2025_U.zip", Configuration(), output);

        Assert.Equal(CompareCommand.CleanExitCode, exitCode);
        using JsonDocument status = JsonDocument.Parse(output.ToString());
        Assert.Equal("ks2/NPD_KS2_2025_U.zip", status.RootElement.GetProperty("path").GetString());
        Assert.Equal("Failed", status.RootElement.GetProperty("status").GetString());
        Assert.Equal("The zip has no data files.", status.RootElement.GetProperty("error").GetString());
        Assert.Equal(1, status.RootElement.GetProperty("attempts").GetInt32());
    }

    [Fact]
    public async Task RunAsync_ZipNotFoundYet_IsNotFound()
    {
        using StringWriter output = new();
        int exitCode = await IngestStatusCommand.RunAsync("ks2/NPD_KS2_2025_U.zip", Configuration(), output);

        Assert.Equal(CompareCommand.CleanExitCode, exitCode);
        using JsonDocument status = JsonDocument.Parse(output.ToString());
        Assert.Equal(IngestStatusCommand.NotFoundStatus, status.RootElement.GetProperty("status").GetString());
    }

    private IConfiguration Configuration() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{GiapDbContext.ConnectionName}"] = postgres.ConnectionString
            })
            .Build();
}
