namespace DfE.GIAP.Core.Ingest;

/// <summary>
/// The rows of a data file that weren't written, and why.
/// </summary>
/// <remarks>
/// With a writer, the rows are written in batches as they're rejected, so a file with millions of rejected rows isn't
/// held in memory: production's KS2 2018/2019 file has 7.6 million. Without one, every row is kept in
/// <see cref="Unwritten"/>.
/// </remarks>
public sealed class IngestRejectedRows
{
    public const int DefaultBatchSize = 10_000;

    private readonly List<IngestRowRejection> _unwritten = [];
    private readonly Func<IReadOnlyList<IngestRowRejection>, CancellationToken, Task>? _write;
    private readonly int _batchSize;

    /// <summary>
    /// Keeps every rejected row in memory.
    /// </summary>
    public IngestRejectedRows()
    {
    }

    /// <param name="write">Writes a batch of rejected rows.</param>
    public IngestRejectedRows(Func<IReadOnlyList<IngestRowRejection>, CancellationToken, Task> write, int batchSize = DefaultBatchSize)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        _write = write;
        _batchSize = batchSize;
    }

    /// <summary>
    /// How many rows have been rejected, including those already written.
    /// </summary>
    public int Count { get; private set; }

    public IngestRowRejection? First { get; private set; }

    /// <summary>
    /// The rejected rows that haven't been written yet; all of them if there's no writer.
    /// </summary>
    public IReadOnlyList<IngestRowRejection> Unwritten => _unwritten;

    /// <summary>
    /// Why a file with no rows to write fails.
    /// </summary>
    public string NoRowsReason => First is { } first
        ? $"All {Count} rows in the data file were rejected. Row {first.RowNumber}: {string.Join(" ", first.Reasons)}"
        : "The data file has no rows.";

    public void Add(IngestRowRejection rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);

        Count++;
        First ??= rejection;
        _unwritten.Add(rejection);
    }

    /// <summary>
    /// Writes the unwritten rows if there's a full batch of them.
    /// </summary>
    public Task WriteIfBatchFullAsync(CancellationToken cancellationToken = default) =>
        _write is not null && _unwritten.Count >= _batchSize ? WriteAsync(cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// Writes the unwritten rows, if there's a writer.
    /// </summary>
    public async Task WriteAsync(CancellationToken cancellationToken = default)
    {
        if (_write is null || _unwritten.Count == 0)
        {
            return;
        }

        await _write(_unwritten, cancellationToken);
        _unwritten.Clear();
    }
}
