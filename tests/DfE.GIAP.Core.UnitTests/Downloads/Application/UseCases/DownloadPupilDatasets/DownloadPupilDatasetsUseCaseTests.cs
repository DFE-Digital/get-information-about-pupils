using System.Text;
using DfE.GIAP.Core.Downloads.Application.Enums;
using DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets;
using DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets.DataDownloads.Aggregators;
using DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets.DataDownloads.FileExports;
using DfE.GIAP.Core.Downloads.Application.UseCases.GetAvailableDatasetsForPupils.Availability.Access.Policies;
using DfE.GIAP.Core.Downloads.Application.UseCases.GetAvailableDatasetsForPupils.Availability.Access.Rules;
using DfE.GIAP.Core.UnitTests.Downloads.TestDoubles;

namespace DfE.GIAP.Core.UnitTests.Downloads.Application.UseCases.DownloadPupilDatasets;

public sealed class DownloadPupilDataUseCaseTests
{
    [Fact]
    public void Constructor_Throws_WhenAggregatorFactoryIsNull()
    {
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        Action act = () => new DownloadPupilDataUseCase(
            null!,
            fileExporter.Object,
            zipBuilder.Object,
            DatasetAccessEvaluatorTestDouble.AllowAll());

        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_Throws_WhenFileExporterIsNull()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        Action act = () => new DownloadPupilDataUseCase(
            factory.Object,
            null!,
            zipBuilder.Object,
            DatasetAccessEvaluatorTestDouble.AllowAll());

        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_Throws_WhenZipBuilderIsNull()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();

        Action act = () => new DownloadPupilDataUseCase(
            factory.Object,
            fileExporter.Object,
            null!,
            DatasetAccessEvaluatorTestDouble.AllowAll());

        Assert.Throws<ArgumentNullException>(act);
    }

    [Fact]
    public void Constructor_Throws_WhenDatasetAccessEvaluatorIsNull()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        Action act = () => new DownloadPupilDataUseCase(
            factory.Object,
            fileExporter.Object,
            zipBuilder.Object,
            null!);

        Assert.Throws<ArgumentNullException>(act);
    }


    [Fact]
    public async Task HandleRequestAsync_ReturnsEmptyResponse_When_NoRecordsExist()
    {
        // Arrange
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        DownloadPupilDataRequest request = new(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.FE_PP],
            DownloadType: PupilDownloadType.FurtherEducation,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: AuthorisationContextTestDouble.Create());

        factory.Setup(f => f.AggregateAsync(
                request.DownloadType,
                request.SelectedPupils,
                request.SelectedDatasets))
            .ReturnsAsync(new PupilDatasetCollection());

        DownloadPupilDataUseCase sut = new(
            factory.Object,
            fileExporter.Object,
            zipBuilder.Object,
            DatasetAccessEvaluatorTestDouble.AllowAll());

        // Act
        DownloadPupilDataResponse result = await sut.HandleRequestAsync(request);

        // Assert
        Assert.Null(result.FileContents);
        Assert.Null(result.FileName);
        Assert.Null(result.ContentType);
    }


    [Fact]
    public async Task HandleRequestAsync_ReturnsSingleFile_When_OneDatasetHasRecords()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        DownloadPupilDataRequest request = new(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.FE_PP],
            DownloadType: PupilDownloadType.FurtherEducation,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: AuthorisationContextTestDouble.Create());

        PupilDatasetCollection datasets = new();
        datasets.FurtherEducationPP.Add(new()
        {
            ULN = "A",
        });

        factory.Setup(f => f.AggregateAsync(
                request.DownloadType,
                request.SelectedPupils,
                request.SelectedDatasets))
            .ReturnsAsync(datasets);

        byte[] exportedBytes = Encoding.UTF8.GetBytes("test");
        fileExporter
            .Setup(e => e.ExportAsync(It.IsAny<IEnumerable<object>>(), FileFormat.Csv, It.IsAny<Stream>()))
            .Callback<IEnumerable<object>, FileFormat, Stream>((records, format, stream) =>
            {
                stream.Write(exportedBytes, 0, exportedBytes.Length);
            })
            .Returns(Task.CompletedTask);

        DownloadPupilDataUseCase sut = new(factory.Object, fileExporter.Object, zipBuilder.Object, DatasetAccessEvaluatorTestDouble.AllowAll());

        DownloadPupilDataResponse result = await sut.HandleRequestAsync(request);

        Assert.Equal("pp_results.csv", result.FileName);
        Assert.Equal("text/csv", result.ContentType);
        Assert.Equal(exportedBytes, result.FileContents);
    }

    [Fact]
    public async Task HandleRequestAsync_ReturnsZip_When_MultipleDatasetsHaveRecords()
    {
        // Arrange
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        DownloadPupilDataRequest request = new(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.FE_PP, Dataset.SEN],
            DownloadType: PupilDownloadType.FurtherEducation,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: AuthorisationContextTestDouble.Create());

        PupilDatasetCollection datasets = new();
        datasets.FurtherEducationPP.Add(new()
        {
            ULN = "A",
        });
        datasets.SEN.Add(new()
        {
            ULN = "A",
        });

        factory.Setup(f => f.AggregateAsync(
                request.DownloadType,
                request.SelectedPupils,
                request.SelectedDatasets))
            .ReturnsAsync(datasets);

        byte[] zipBytes = Encoding.UTF8.GetBytes("zipcontent");
        zipBuilder
            .Setup(z => z.CreateZipAsync(It.IsAny<Dictionary<string, Func<Stream, Task>>>()))
            .ReturnsAsync(zipBytes);

        DownloadPupilDataUseCase sut = new(factory.Object, fileExporter.Object, zipBuilder.Object, DatasetAccessEvaluatorTestDouble.AllowAll());

        // Act
        DownloadPupilDataResponse result = await sut.HandleRequestAsync(request);

        // Assert
        Assert.Equal("fe_results.zip", result.FileName);
        Assert.Equal("application/zip", result.ContentType);
        Assert.Equal(zipBytes, result.FileContents);
    }


    [Fact]
    public async Task HandleRequestAsync_CallsAggregatorWithCorrectArguments()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        Mock<IDelimitedFileExporter> fileExporter = new();
        Mock<IZipArchiveBuilder> zipBuilder = new();

        DownloadPupilDataRequest request = new(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.PP],
            DownloadType: PupilDownloadType.PupilPremium,
            FileFormat: FileFormat.Csv);

        factory.Setup(f => f.AggregateAsync(
                request.DownloadType,
                request.SelectedPupils,
                request.SelectedDatasets))
            .ReturnsAsync(new PupilDatasetCollection());

        DownloadPupilDataUseCase sut = new(factory.Object, fileExporter.Object, zipBuilder.Object, DatasetAccessEvaluatorTestDouble.AllowAll());

        await sut.HandleRequestAsync(request);

        factory.Verify(f => f.AggregateAsync(
            request.DownloadType,
            request.SelectedPupils,
            request.SelectedDatasets),
            Times.Once);
    }

    [Fact]
    public async Task HandleRequestAsync_DoesNotDownloadNpdDatasetsTheUserCannotAccess()
    {
        // A primary school can download KS2 but not KS4.
        IAuthorisationContext primarySchool = AuthorisationContextTestDouble.Create(
            isEstablishment: true, statutoryAgeLow: 4, statutoryAgeHigh: 11);
        DatasetAccessPolicyEvaluator evaluator = new(new Dictionary<Dataset, IDatasetAccessRule>
        {
            [Dataset.KS2] = DatasetAccessPolicies.KS2(),
            [Dataset.KS4] = DatasetAccessPolicies.KS4(),
        });

        Mock<IPupilDatasetAggregatorFactory> factory = new();
        factory
            .Setup(f => f.AggregateAsync(It.IsAny<PupilDownloadType>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<Dataset>>()))
            .ReturnsAsync(new PupilDatasetCollection());

        DownloadPupilDataUseCase sut = new(factory.Object, new Mock<IDelimitedFileExporter>().Object, new Mock<IZipArchiveBuilder>().Object, evaluator);

        await sut.HandleRequestAsync(new DownloadPupilDataRequest(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.KS2, Dataset.KS4],
            DownloadType: PupilDownloadType.NPD,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: primarySchool));

        factory.Verify(f => f.AggregateAsync(
            PupilDownloadType.NPD,
            It.IsAny<IEnumerable<string>>(),
            It.Is<IEnumerable<Dataset>>(datasets => datasets.SequenceEqual(new[] { Dataset.KS2 }))),
            Times.Once);
    }

    [Theory]
    [InlineData(PupilDownloadType.NPD, Dataset.KS4)]
    [InlineData(PupilDownloadType.FurtherEducation, Dataset.SEN)]
    public async Task HandleRequestAsync_ReturnsEmptyResponse_When_UserCannotAccessAnySelectedDataset(PupilDownloadType downloadType, Dataset dataset)
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        DownloadPupilDataUseCase sut = new(factory.Object, new Mock<IDelimitedFileExporter>().Object, new Mock<IZipArchiveBuilder>().Object, DatasetAccessEvaluatorTestDouble.DenyAll());

        DownloadPupilDataResponse result = await sut.HandleRequestAsync(new DownloadPupilDataRequest(
            SelectedPupils: ["A"],
            SelectedDatasets: [dataset],
            DownloadType: downloadType,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: AuthorisationContextTestDouble.Create()));

        Assert.Null(result.FileContents);
        factory.Verify(f => f.AggregateAsync(It.IsAny<PupilDownloadType>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<Dataset>>()), Times.Never);
    }

    [Theory]
    [InlineData(PupilDownloadType.NPD, Dataset.KS2)]
    [InlineData(PupilDownloadType.FurtherEducation, Dataset.SEN)]
    public async Task HandleRequestAsync_Throws_When_NoAuthorisationContextForCheckedDownloadType(PupilDownloadType downloadType, Dataset dataset)
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        DownloadPupilDataUseCase sut = new(factory.Object, new Mock<IDelimitedFileExporter>().Object, new Mock<IZipArchiveBuilder>().Object, DatasetAccessEvaluatorTestDouble.AllowAll());

        await Assert.ThrowsAsync<ArgumentException>(() => sut.HandleRequestAsync(new DownloadPupilDataRequest(
            SelectedPupils: ["A"],
            SelectedDatasets: [dataset],
            DownloadType: downloadType,
            FileFormat: FileFormat.Csv)));

        factory.Verify(f => f.AggregateAsync(It.IsAny<PupilDownloadType>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<Dataset>>()), Times.Never);
    }

    [Fact]
    public async Task HandleRequestAsync_DropsDatasetsNotSupportedByTheDownloadType()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        factory
            .Setup(f => f.AggregateAsync(It.IsAny<PupilDownloadType>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<Dataset>>()))
            .ReturnsAsync(new PupilDatasetCollection());
        DownloadPupilDataUseCase sut = new(factory.Object, new Mock<IDelimitedFileExporter>().Object, new Mock<IZipArchiveBuilder>().Object, DatasetAccessEvaluatorTestDouble.AllowAll());

        await sut.HandleRequestAsync(new DownloadPupilDataRequest(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.KS2, Dataset.SEN, Dataset.PP],
            DownloadType: PupilDownloadType.NPD,
            FileFormat: FileFormat.Csv,
            AuthorisationContext: AuthorisationContextTestDouble.Create()));

        factory.Verify(f => f.AggregateAsync(
            PupilDownloadType.NPD,
            It.IsAny<IEnumerable<string>>(),
            It.Is<IEnumerable<Dataset>>(datasets => datasets.SequenceEqual(new[] { Dataset.KS2 }))),
            Times.Once);
    }

    [Fact]
    public async Task HandleRequestAsync_DoesNotCheckAccess_ForPupilPremiumDownloads()
    {
        Mock<IPupilDatasetAggregatorFactory> factory = new();
        factory
            .Setup(f => f.AggregateAsync(It.IsAny<PupilDownloadType>(), It.IsAny<IEnumerable<string>>(), It.IsAny<IEnumerable<Dataset>>()))
            .ReturnsAsync(new PupilDatasetCollection());
        DownloadPupilDataUseCase sut = new(factory.Object, new Mock<IDelimitedFileExporter>().Object, new Mock<IZipArchiveBuilder>().Object, DatasetAccessEvaluatorTestDouble.DenyAll());

        await sut.HandleRequestAsync(new DownloadPupilDataRequest(
            SelectedPupils: ["A"],
            SelectedDatasets: [Dataset.PP],
            DownloadType: PupilDownloadType.PupilPremium,
            FileFormat: FileFormat.Csv));

        factory.Verify(f => f.AggregateAsync(
            PupilDownloadType.PupilPremium,
            It.IsAny<IEnumerable<string>>(),
            It.Is<IEnumerable<Dataset>>(datasets => datasets.SequenceEqual(new[] { Dataset.PP }))),
            Times.Once);
    }
}
