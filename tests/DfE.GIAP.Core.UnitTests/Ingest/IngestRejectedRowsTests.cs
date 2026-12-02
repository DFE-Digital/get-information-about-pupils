using DfE.GIAP.Core.Ingest;

namespace DfE.GIAP.Core.UnitTests.Ingest;

public class IngestRejectedRowsTests
{
    [Fact]
    public async Task WithoutAWriter_KeepsEveryRow()
    {
        IngestRejectedRows rejectedRows = new();

        for (int i = 1; i <= 3; i++)
        {
            rejectedRows.Add(Rejection(i));
            await rejectedRows.WriteIfBatchFullAsync();
        }

        await rejectedRows.WriteAsync();

        Assert.Equal([1, 2, 3], rejectedRows.Unwritten.Select(r => r.RowNumber));
        Assert.Equal(3, rejectedRows.Count);
    }

    [Fact]
    public async Task WithAWriter_WritesFullBatches_ThenTheRest()
    {
        List<int[]> batches = [];
        IngestRejectedRows rejectedRows = new(
            (rows, _) =>
            {
                batches.Add([.. rows.Select(r => r.RowNumber)]);
                return Task.CompletedTask;
            },
            batchSize: 2);

        for (int i = 1; i <= 5; i++)
        {
            await rejectedRows.WriteIfBatchFullAsync();
            rejectedRows.Add(Rejection(i));
        }

        await rejectedRows.WriteAsync();

        Assert.Equal([[1, 2], [3, 4], [5]], batches);
        Assert.Empty(rejectedRows.Unwritten);
        Assert.Equal(5, rejectedRows.Count);
        Assert.Equal(1, rejectedRows.First!.RowNumber);
    }

    [Fact]
    public void NoRowsReason_NamesTheCountAndTheFirstRowsReasons()
    {
        IngestRejectedRows rejectedRows = new((_, _) => Task.CompletedTask);
        Assert.Equal("The data file has no rows.", rejectedRows.NoRowsReason);

        rejectedRows.Add(new IngestRowRejection(1, new Dictionary<string, string?>(), ["UPN is missing.", "DOB isn't a valid date: 'x'."]));
        rejectedRows.Add(Rejection(2));

        Assert.Equal("All 2 rows in the data file were rejected. Row 1: UPN is missing. DOB isn't a valid date: 'x'.", rejectedRows.NoRowsReason);
    }

    private static IngestRowRejection Rejection(int rowNumber) =>
        new(rowNumber, new Dictionary<string, string?> { ["UPN"] = null }, ["UPN is missing."]);
}
