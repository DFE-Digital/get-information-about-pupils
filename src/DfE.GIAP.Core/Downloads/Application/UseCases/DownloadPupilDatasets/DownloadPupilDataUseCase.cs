using DfE.GIAP.Core.Downloads.Application.Enums;
using DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets.DataDownloads.Aggregators;
using DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets.DataDownloads.FileExports;
using DfE.GIAP.Core.Downloads.Application.UseCases.GetAvailableDatasetsForPupils.Availability;
using DfE.GIAP.Core.Downloads.Application.UseCases.GetAvailableDatasetsForPupils.Availability.Access.Policies;

namespace DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets;

public class DownloadPupilDataUseCase : IUseCase<DownloadPupilDataRequest, DownloadPupilDataResponse>
{
    private readonly IPupilDatasetAggregatorFactory _pupilDatasetAggregatorFactory;
    private readonly IDelimitedFileExporter _fileExporter;
    private readonly IZipArchiveBuilder _zipArchiveBuilder;
    private readonly IDatasetAccessEvaluator _datasetAccessEvaluator;

    public DownloadPupilDataUseCase(
        IPupilDatasetAggregatorFactory downloadDatasetAggregator,
        IDelimitedFileExporter fileExporter,
        IZipArchiveBuilder zipArchiveBuilder,
        IDatasetAccessEvaluator datasetAccessEvaluator)
    {
        ArgumentNullException.ThrowIfNull(downloadDatasetAggregator);
        ArgumentNullException.ThrowIfNull(fileExporter);
        ArgumentNullException.ThrowIfNull(zipArchiveBuilder);
        ArgumentNullException.ThrowIfNull(datasetAccessEvaluator);
        _pupilDatasetAggregatorFactory = downloadDatasetAggregator;
        _fileExporter = fileExporter;
        _zipArchiveBuilder = zipArchiveBuilder;
        _datasetAccessEvaluator = datasetAccessEvaluator;
    }

    public async Task<DownloadPupilDataResponse> HandleRequestAsync(DownloadPupilDataRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // The options page only offers datasets the user may download, but the datasets come back in
        // the form post, so check them again here.
        List<Dataset> permittedDatasets = GetPermittedDatasets(request);
        if (permittedDatasets.Count == 0)
            return new DownloadPupilDataResponse();

        PupilDatasetCollection datasets = await _pupilDatasetAggregatorFactory
            .AggregateAsync(request.DownloadType, request.SelectedPupils, permittedDatasets);

        Dictionary<string, Func<Stream, Task>> fileStreams = BuildFiles(datasets, permittedDatasets, request.FileFormat);
        if (!fileStreams.Any())
            return new DownloadPupilDataResponse();

        if (fileStreams.Count == 1)
            return await BuildSingleFileResponse(fileStreams, request);

        return await BuildZipResponse(fileStreams, request);
    }


    // -------------------------
    // Helpers
    // -------------------------
    private List<Dataset> GetPermittedDatasets(DownloadPupilDataRequest request)
    {
        IReadOnlyCollection<Dataset> supported = AvailableDatasetsByDownloadType.GetSupportedDatasets(request.DownloadType);
        List<Dataset> datasets = request.SelectedDatasets.Distinct().Where(supported.Contains).ToList();

        // Pupil premium downloads have a fixed dataset and have never been checked against the
        // pupil premium access policy, so they stay unchecked.
        if (request.DownloadType == PupilDownloadType.PupilPremium)
            return datasets;

        if (request.AuthorisationContext is null)
            throw new ArgumentException(
                $"An authorisation context is required for {request.DownloadType} downloads.",
                nameof(request));

        return datasets.Where(dataset => _datasetAccessEvaluator.HasAccess(request.AuthorisationContext, dataset)).ToList();
    }

    private Dictionary<string, Func<Stream, Task>> BuildFiles(
        PupilDatasetCollection datasets,
        IEnumerable<Dataset> permittedDatasets,
        FileFormat fileFormat)
    {
        Dictionary<string, Func<Stream, Task>> writers = new();
        foreach (Dataset dataset in permittedDatasets)
        {
            List<object> records = datasets.GetRecords(dataset).ToList();
            if (!records.Any())
                continue;

            string baseName = GetBaseFileName(dataset);
            string ext = fileFormat == FileFormat.Csv ? "csv" : "tab";
            string fileName = $"{baseName}.{ext}";

            writers.Add(fileName, stream => _fileExporter.ExportAsync(records, fileFormat, stream));
        }

        return writers;
    }

    private static async Task<DownloadPupilDataResponse> BuildSingleFileResponse(
        Dictionary<string, Func<Stream, Task>> fileWriters,
        DownloadPupilDataRequest request)
    {
        (string? fileName, Func<Stream, Task>? writer) = fileWriters.First();

        using MemoryStream ms = new();
        await writer(ms);

        return new DownloadPupilDataResponse(
            ms.ToArray(),
            fileName,
            GetContentType(request.FileFormat));
    }

    private async Task<DownloadPupilDataResponse> BuildZipResponse(
        Dictionary<string, Func<Stream, Task>> fileWriters,
        DownloadPupilDataRequest request)
    {
        byte[] zipBytes = await _zipArchiveBuilder.CreateZipAsync(fileWriters);

        string zipName = request.DownloadType switch
        {
            PupilDownloadType.NPD => "npd_results.zip",
            PupilDownloadType.PupilPremium => "pp_results.zip",
            PupilDownloadType.FurtherEducation => "fe_results.zip",
            _ => $"{request.DownloadType.ToString().ToLower()}_results.zip"
        };

        return new DownloadPupilDataResponse(zipBytes, zipName, "application/zip");
    }

    private static string GetContentType(FileFormat format) =>
        format == FileFormat.Csv ? "text/csv" : "text/plain";

    private static string GetBaseFileName(Dataset dataset) =>
        dataset switch
        {
            Dataset.FE_PP => "pp_results",
            Dataset.SEN => "sen_results",
            Dataset.PP => "pp_search_results",
            Dataset.KS1 => "ks1_results",
            Dataset.KS2 => "ks2_results",
            Dataset.KS4 => "ks4_results",
            Dataset.Census_Autumn => "census_autumn_results",
            Dataset.Census_Spring => "census_spring_results",
            Dataset.Census_Summer => "census_summer_results",
            Dataset.EYFSP => "eyfsp_results",
            Dataset.Phonics => "phonics_results",
            Dataset.MTC => "mtc_results",
            _ => "results"
        };
}

