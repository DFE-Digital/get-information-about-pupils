using DfE.GIAP.Core.Common.Application;
using DfE.GIAP.Core.Downloads.Application.Enums;
using DfE.GIAP.Core.Downloads.Application.UseCases.GetAvailableDatasetsForPupils.Availability.Access.Policies;

namespace DfE.GIAP.Core.Downloads.Application.UseCases.DownloadPupilDatasets;

/// <param name="AuthorisationContext">
/// Required for NPD and further education downloads, whose selected datasets are checked against
/// the user's dataset access. Pupil premium downloads don't check it.
/// </param>
public record DownloadPupilDataRequest(
    IEnumerable<string> SelectedPupils,
    IEnumerable<Dataset> SelectedDatasets,
    PupilDownloadType DownloadType,
    FileFormat FileFormat,
    IAuthorisationContext? AuthorisationContext = null) : IUseCaseRequest<DownloadPupilDataResponse>;
