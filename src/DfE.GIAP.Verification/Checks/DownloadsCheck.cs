using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Ingest;
using DfE.GIAP.Core.PupilData;
using DfE.GIAP.Verification.Comparison;
using DfE.GIAP.Verification.Reports;
using DfE.GIAP.Verification.Sources;

namespace DfE.GIAP.Verification.Checks;

/// <summary>
/// Compares the prepared downloads in the new pipeline's <c>downloads</c> container with those in the old pipeline's
/// <c>giapdownloads</c> container.
/// </summary>
public sealed class DownloadsCheck(BlobContainerClient newContainer, BlobContainerClient oldContainer, CheckOptions options)
{
    // The folders prepared downloads are written to; giapdownloads has other files too, e.g. metadata documents
    private static readonly string[] _prefixes = ["LA/", "School/", "MAT/", "SAT/"];

    /// <param name="scope">
    /// The zips being compared, or <see langword="null"/> to compare every file.
    /// </param>
    public async Task CompareAsync(DataFileScope? scope, VerificationReport report, CancellationToken cancellationToken = default)
    {
        Dictionary<string, DateTimeOffset?> newFiles = await ListAsync(newContainer, cancellationToken);
        Dictionary<string, DateTimeOffset?> oldFiles = await ListAsync(oldContainer, cancellationToken);

        IReadOnlyList<PreparedDownloadAudience> audiences = scope is null ? [] : GetAudiences(scope.DataFiles);

        string[] paths =
        [
            .. newFiles.Keys.Union(oldFiles.Keys)
                .Where(p => scope is null || IsInScope(p, newFiles.GetValueOrDefault(p), oldFiles.GetValueOrDefault(p), scope.FirstSeenAt, audiences))
                .Order(StringComparer.Ordinal)
        ];

        await Parallel.ForEachAsync(
            paths,
            new ParallelOptions { MaxDegreeOfParallelism = options.Concurrency, CancellationToken = cancellationToken },
            async (path, ct) =>
            {
                if (!newFiles.ContainsKey(path))
                {
                    report.Add(new Difference(DownloadComparer.Comparison, DifferenceKinds.MissingInNew, path.Split('/')[0], Field: null, path));
                }
                else if (!oldFiles.ContainsKey(path))
                {
                    report.Add(new Difference(DownloadComparer.Comparison, DifferenceKinds.MissingInOld, path.Split('/')[0], Field: null, path));
                }
                else
                {
                    byte[] newContent = (await newContainer.GetBlobClient(path).DownloadContentAsync(ct)).Value.Content.ToArray();
                    byte[] oldContent = (await oldContainer.GetBlobClient(path).DownloadContentAsync(ct)).Value.Content.ToArray();

                    foreach (Difference difference in DownloadComparer.Compare(path, newContent, oldContent))
                    {
                        report.Add(difference);
                    }
                }

                report.AddCompared(DownloadComparer.Comparison, 1);
            });
    }

    /// <summary>
    /// Whether a file is compared in a comparison of particular zips: it's one of the files their data files are
    /// written to, whenever either side wrote it, or it has changed on either side since the first zip was uploaded.
    /// </summary>
    /// <remarks>
    /// The names catch a file only the old pipeline wrote when the new pipeline has been replayed since, as the old
    /// side's files are older than the replay. The time catches files whose names aren't known, e.g. if the old
    /// pipeline writes a kind of file the new one doesn't.
    /// </remarks>
    internal static bool IsInScope(
        string path,
        DateTimeOffset? newLastModified,
        DateTimeOffset? oldLastModified,
        DateTime since,
        IReadOnlyList<PreparedDownloadAudience> audiences) =>
        newLastModified >= since || oldLastModified >= since || audiences.Any(a => a.IsFile(path));

    /// <summary>
    /// The prepared downloads the data files are written to.
    /// </summary>
    internal static IReadOnlyList<PreparedDownloadAudience> GetAudiences(IEnumerable<ScopedDataFile> dataFiles) =>
        [
            .. dataFiles.Select(f => f.Attributes).OfType<IngestDataFileAttributes>().SelectMany(a => a switch
            {
                // An amended pupil premium file fails, so it writes none
                { Dataset: IngestDataset.PupilPremium, IngestVersion: not IngestVersion.Amended } =>
                    PupilPremiumPreparedDownloads.GetAudiences(a),
                { Dataset: IngestDataset.ChildrenLookedAfterKs2 or IngestDataset.ChildrenLookedAfterKs4 } =>
                    [ChildrenLookedAfterDatasetProcessor.GetAudience(a, [])],
                _ => []
            })
        ];

    private static async Task<Dictionary<string, DateTimeOffset?>> ListAsync(BlobContainerClient container, CancellationToken cancellationToken)
    {
        Dictionary<string, DateTimeOffset?> files = new(StringComparer.Ordinal);

        foreach (string prefix in _prefixes)
        {
            await foreach (BlobItem item in container.GetBlobsAsync(prefix: prefix, cancellationToken: cancellationToken))
            {
                files[item.Name] = item.Properties.LastModified;
            }
        }

        return files;
    }
}
