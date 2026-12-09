using DfE.GIAP.Core.Ingest;

namespace DfE.GIAP.Core.UnitTests.Ingest;

public class PreparedDownloadAudienceTests
{
    [Theory]
    [InlineData("LA/201/pp2425_201_1.csv", true)]
    [InlineData("LA/9/pp2425_9_1.csv", true)]
    [InlineData("LA/201/pp2425_201_2.csv", false)]
    [InlineData("LA/201/pp2324_201_1.csv", false)]
    [InlineData("LA/201/pp2425_201_AP_1.csv", false)]
    [InlineData("LA/201/pp2425__1.csv", false)]
    [InlineData("School/100000/pp2425_201_1.csv", false)]
    [InlineData("LA/pp2425_201_1.csv", false)]
    [InlineData("LA/201/x/pp2425_201_1.csv", false)]
    [InlineData("LA/201/pp2425_201_1.txt", false)]
    public void IsFile_WithAStar_MatchesAnyOrganisation(string blobName, bool expected) =>
        Assert.Equal(expected, Audience("pp2425_*_1").IsFile(blobName));

    [Theory]
    [InlineData("LA/201/ks4_2025_cla.csv", true)]
    [InlineData("LA/202/ks4_2025_cla.csv", true)]
    [InlineData("LA/201/ks2_2025_cla.csv", false)]
    public void IsFile_WithoutAStar_MatchesTheName(string blobName, bool expected) =>
        Assert.Equal(expected, Audience("ks4_2025_cla").IsFile(blobName));

    private static PreparedDownloadAudience Audience(string fileName) => new("LA", "LA", fileName, []);
}
