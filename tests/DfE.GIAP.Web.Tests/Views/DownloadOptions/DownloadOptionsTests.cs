using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using DfE.GIAP.Web.Constants;
using DfE.GIAP.Web.Enums;
using DfE.GIAP.Web.Features.Search.LegacyModels;
using DfE.GIAP.Web.ViewComponents;

namespace DfE.GIAP.Web.Tests.Views.DownloadOptions;

public sealed class DownloadOptionsTests : IClassFixture<HostFixture>
{
    private readonly HostFixture _hostFixture;

    public DownloadOptionsTests(HostFixture hostFixture) => _hostFixture = hostFixture;

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(Messages.Search.Errors.SelectOneOrMoreDataTypes, false, true)]
    [InlineData(Messages.Search.Errors.SelectFileType, true, true)]
    [InlineData(Messages.Search.Errors.SelectOneOrMoreDataTypes, false, false)]
    public async Task RendersAccessibleGroupsAndFieldErrors(string? error, bool formatError, bool showTab)
    {
        DownloadOptionsViewComponent.DownloadOptionsModel model = new()
        {
            DownloadTypes = [new SearchDownloadDataType { Name = "Census", Value = "Census" }],
            DownloadFileType = DownloadFileType.CSV,
            ShowTABDownloadType = showTab,
            ErrorDetails = error
        };

        IHtmlDocument document = await _hostFixture.RenderViewAsync(
            "/Views/Shared/Components/DownloadOptions/Default.cshtml", model);

        IElement checkbox = Assert.Single(document.QuerySelectorAll("input[type=checkbox]"));
        Assert.Equal("SelectedDownloadOptions", checkbox.GetAttribute("name"));
        Assert.Equal("download--census--chkbox", checkbox.Id);
        Assert.Equal("Census", checkbox.GetAttribute("value"));
        Assert.Equal("Census", document.QuerySelector($"label[for='{checkbox.Id}']")?.TextContent.Trim());
        Assert.Equal("Select data type", document.QuerySelector("#download-options")?.TextContent.Trim());

        Assert.Equal(error is null ? 0 : 1, document.QuerySelectorAll(".govuk-error-message").Length);
        IElement? errorMessage = document.QuerySelector(".govuk-error-message");
        Assert.Equal(
            error is not null && !formatError,
            errorMessage is not null &&
            checkbox.Closest("fieldset")?.GetAttribute("aria-describedby")?.Split(' ').Contains(errorMessage.Id) == true);

        IHtmlCollection<IElement> radios = document.QuerySelectorAll("input[type=radio]");
        Assert.Equal(showTab ? 2 : 0, radios.Length);
        if (showTab)
        {
            Assert.Equal("Select format", document.QuerySelector("#download-format")?.TextContent.Trim());
            Assert.All(radios, radio => Assert.Equal("DownloadFileType", radio.GetAttribute("name")));
            Assert.Equal("download-option--csv-format--radio-button", radios[0].Id);
            Assert.True(radios[0].HasAttribute("checked"));
            Assert.Equal(
                formatError,
                errorMessage is not null &&
                radios[0].Closest("fieldset")?.GetAttribute("aria-describedby")?.Split(' ').Contains(errorMessage.Id) == true);
        }
        else
        {
            Assert.Equal("CSV", document.QuerySelector("input[type=hidden][name=DownloadFileType]")?.GetAttribute("value"));
        }
    }
}
