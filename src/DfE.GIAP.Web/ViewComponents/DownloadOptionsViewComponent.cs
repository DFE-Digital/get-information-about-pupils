using DfE.GIAP.Web.Enums;
using DfE.GIAP.Web.Features.Search.LegacyModels;
using Microsoft.AspNetCore.Mvc;

namespace DfE.GIAP.Web.ViewComponents;

public class DownloadOptionsViewComponent : ViewComponent
{
    public IViewComponentResult Invoke(
        IEnumerable<SearchDownloadDataType> downloadDataTypes,
        DownloadFileType downloadFileType,
        bool showTABDownloadType,
        string errorDetails = null)
    {
        return View(new DownloadOptionsModel()
        {
            DownloadTypes = downloadDataTypes,
            DownloadFileType = downloadFileType,
            ShowTABDownloadType = showTABDownloadType,
            ErrorDetails = errorDetails
        });
    }

    public class DownloadOptionsModel
    {
        public IEnumerable<SearchDownloadDataType> DownloadTypes { get; set; }
        public DownloadFileType DownloadFileType { get; set; }
        public bool ShowTABDownloadType { get; set; }
        public string ErrorDetails { get; set; }
        public string[] SelectedDownloadOptions { get; set; }
        public bool HasFormatError => ShowTABDownloadType && ErrorDetails == Constants.Messages.Search.Errors.SelectFileType;
    }
}
