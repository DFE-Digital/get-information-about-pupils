using DfE.GIAP.Core.Common.Infrastructure.Postgres.Models;
using DfE.GIAP.Core.Ingest;
using DfE.GIAP.Verification.Checks;
using DfE.GIAP.Verification.Sources;

namespace DfE.GIAP.Verification.Tests.Checks;

public class DownloadsCheckTests
{
    private static readonly DateTime _since = new(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset _before = _since.AddDays(-7);
    private static readonly DateTimeOffset _after = _since.AddHours(1);

    [Fact]
    public void IsInScope_ScopedFileOnlyTheOldPipelineWroteBeforehand_IsCompared()
    {
        IReadOnlyList<PreparedDownloadAudience> audiences = DownloadsCheck.GetAudiences([PupilPremium("NPD_pupil-premium_2425_U.txt")]);

        Assert.True(DownloadsCheck.IsInScope("LA/201/pp2425_201_1.csv", newLastModified: null, _before, _since, audiences));
    }

    [Fact]
    public void IsInScope_OtherFileUnchangedSince_IsNotCompared()
    {
        IReadOnlyList<PreparedDownloadAudience> audiences = DownloadsCheck.GetAudiences([PupilPremium("NPD_pupil-premium_2425_U.txt")]);

        Assert.False(DownloadsCheck.IsInScope("LA/201/pp2324_201_1.csv", _before, _before, _since, audiences));
    }

    [Fact]
    public void IsInScope_OtherFileChangedSince_IsCompared() =>
        Assert.True(DownloadsCheck.IsInScope("LA/201/census_2425.csv", newLastModified: null, _after, _since, []));

    [Fact]
    public void GetAudiences_PupilPremium_HasEveryFolder()
    {
        IReadOnlyList<PreparedDownloadAudience> audiences = DownloadsCheck.GetAudiences([PupilPremium("NPD_pupil-premium_2425_F.txt")]);

        Assert.Equal(
            ["LA/pp2425_*_2", "School/pp2425_*_2", "MAT/pp2425_*_2", "SAT/pp2425_*_2", "LA/pp2425_*_AP_2"],
            audiences.Select(a => $"{a.FolderName}/{a.FileName}"));
    }

    [Fact]
    public void GetAudiences_ChildrenLookedAfter_IsTheLaFile()
    {
        ScopedDataFile file = DataFile("cla-ks4/GIAP_CLA_KS4_2025.zip", "GIAP_CLA_KS4_2025.txt");

        PreparedDownloadAudience audience = Assert.Single(DownloadsCheck.GetAudiences([file]));

        Assert.True(audience.IsFile("LA/201/ks4_2025_cla.csv"));
    }

    [Theory]
    [InlineData("pupil-premium/NPD_pupil-premium_2425_A.zip", "NPD_pupil-premium_2425_A.txt")]
    [InlineData("ks2/NPD_KS2_2025_U.zip", "NPD_KS2_2025_U_KtS.txt")]
    [InlineData("ks2/NPD_KS2_2025_U.zip", "not a data file name.txt")]
    public void GetAudiences_DataFileWithNoPreparedDownloads_HasNone(string filePath, string dataFileName) =>
        Assert.Empty(DownloadsCheck.GetAudiences([DataFile(filePath, dataFileName)]));

    private static ScopedDataFile PupilPremium(string dataFileName) =>
        DataFile($"pupil-premium/{Path.ChangeExtension(dataFileName, ".zip")}", dataFileName);

    private static ScopedDataFile DataFile(string filePath, string dataFileName)
    {
        (IngestFolder folder, _) = IngestFolder.ParseFilePath(filePath);
        return new ScopedDataFile(filePath, dataFileName, folder, DataFileScope.TryParse(dataFileName));
    }
}
