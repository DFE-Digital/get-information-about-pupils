using Microsoft.Extensions.Configuration;

namespace DfE.GIAP.Core.Common.DataSources;

/// <summary>
/// Which data store each feature reads from while the consolidation moves them to Postgres. Read once at startup to
/// choose the services to register, so changing a source needs a restart.
/// </summary>
public sealed class DataSourcesOptions
{
    public const string SectionName = "DataSources";

    public SearchDataSource Search { get; set; } = SearchDataSource.AzureSearch;

    /// <summary>
    /// Where the pupil data for downloads, CTF files and dataset availability is read from.
    /// </summary>
    public PupilDataSource PupilData { get; set; } = PupilDataSource.CosmosDb;

    /// <summary>
    /// Whether any feature reads from Postgres, so the GIAP database is needed.
    /// </summary>
    public bool UsesPostgres => Search == SearchDataSource.Postgres || PupilData == PupilDataSource.Postgres;

    public static DataSourcesOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetSection(SectionName).Get<DataSourcesOptions>() ?? new DataSourcesOptions();
    }
}
