using DfE.GIAP.Core.Ingest;

namespace DfE.GIAP.Core.UnitTests.Ingest;

public class IngestFolderTests
{
    [Theory]
    [InlineData("phonics", "NPD_PHONICS_2025_U.zip")]
    // As production's phonics zips are named
    [InlineData("phonics", "NPD_Phonics_2024_U_GIAP.zip")]
    [InlineData("ks2", "npd_ks2_2025_u.zip")]
    [InlineData("pupil-premium", "NPD_Pupil-Premium_FFD_CLA_2425_U.zip")]
    [InlineData("cla-ks4", "GIAP_CLA_KS4_2025.zip")]
    public void AcceptsZipName_StartsWithPrefixInAnyCase_ReturnsTrue(string folder, string zipName) =>
        Assert.True(IngestFolder.Get(folder).AcceptsZipName(zipName));

    [Theory]
    [InlineData("phonics", "NPD_KS2_2025_U.zip")]
    [InlineData("phonics", "Phonics_2025_U.zip")]
    [InlineData("ks2", "XNPD_KS2_2025_U.zip")]
    public void AcceptsZipName_WithoutPrefix_ReturnsFalse(string folder, string zipName) =>
        Assert.False(IngestFolder.Get(folder).AcceptsZipName(zipName));
}
