// Helper for ingest_loop.py: enqueues Worker jobs in Hangfire and works with the test Azurite.
//
//   dotnet run harness.cs -- import-gias | poll | replay <path>     enqueues the job and prints its ID
//   dotnet run harness.cs -- create-containers <name>...
//   dotnet run harness.cs -- upload <container> <blob> <file>
//   dotnet run harness.cs -- exists <container> <blob>              prints true or false
//   dotnet run harness.cs -- list <container>                       prints name, size and MD5 (base64), tab-separated
//
// Reads ConnectionStrings__GiapDb and ConnectionStrings__IngestStorage from the environment, as the Worker does.
#:project ../../src/DfE.GIAP.Core/DfE.GIAP.Core.csproj
#:package Hangfire.Core
#:package Hangfire.PostgreSql
// File-based apps default to AOT, which disables the dynamic code Dapper (in Hangfire.PostgreSql) needs
#:property PublishAot=false

using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using DfE.GIAP.Core.Jobs;
using Hangfire;
using Hangfire.PostgreSql;

static string Setting(string name) =>
    Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");

BlobServiceClient Storage() => new(Setting("ConnectionStrings__IngestStorage"));

BackgroundJobClient Jobs()
{
    // The same storage settings as the Worker
    GlobalConfiguration.Configuration
        .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
        .UseSimpleAssemblyNameTypeSerializer()
        .UseRecommendedSerializerSettings()
        .UsePostgreSqlStorage(
            options => options.UseNpgsqlConnection(Setting("ConnectionStrings__GiapDb")),
            new PostgreSqlStorageOptions { SchemaName = "hangfire", PrepareSchemaIfNecessary = false });
    return new BackgroundJobClient();
}

switch (args)
{
    case ["import-gias"]:
        Console.WriteLine(Jobs().Enqueue<ImportGiasDataJob>(job => job.ExecuteAsync(CancellationToken.None)));
        break;
    case ["poll"]:
        Console.WriteLine(Jobs().Enqueue<PollIngestUploadsJob>(job => job.ExecuteAsync(CancellationToken.None)));
        break;
    case ["replay", string path]:
        // As requeueing the job from the dashboard does; it goes on the ingest queue from the job's [Queue]
        Console.WriteLine(Jobs().Enqueue<ProcessIngestFileJob>(job => job.ExecuteAsync(path, CancellationToken.None)));
        break;
    case ["create-containers", .. string[] names]:
        foreach (string name in names)
        {
            await Storage().GetBlobContainerClient(name).CreateIfNotExistsAsync();
        }
        break;
    case ["upload", string container, string blob, string file]:
        // Fails if the blob exists, as an upload to a real container would be a new blob
        await Storage().GetBlobContainerClient(container).GetBlobClient(blob).UploadAsync(file, overwrite: false);
        break;
    case ["exists", string container, string blob]:
        Console.WriteLine((await Storage().GetBlobContainerClient(container).GetBlobClient(blob).ExistsAsync()).Value ? "true" : "false");
        break;
    case ["list", string container]:
        await foreach (BlobItem item in Storage().GetBlobContainerClient(container).GetBlobsAsync())
        {
            byte[]? md5 = item.Properties.ContentHash;
            Console.WriteLine($"{item.Name}\t{item.Properties.ContentLength}\t{(md5 is null ? "" : Convert.ToBase64String(md5))}");
        }
        break;
    default:
        Console.Error.WriteLine("Usage: harness.cs import-gias | poll | replay <path> | create-containers <name>... | upload <container> <blob> <file> | exists <container> <blob> | list <container>");
        return 2;
}

return 0;
