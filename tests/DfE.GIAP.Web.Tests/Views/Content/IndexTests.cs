using AngleSharp.Html.Dom;
using DfE.GIAP.Web.Features.Content;
using DfE.GIAP.Web.Features.Content.Models;

namespace DfE.GIAP.Web.Tests.Views.Content;

public sealed class IndexTests : IClassFixture<HostFixture>
{
    private readonly HostFixture _hostFixture;

    public IndexTests(HostFixture hostFixture) => _hostFixture = hostFixture;

    [Fact]
    public async Task Index_RendersContentOptionAndSubmitButton()
    {
        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Content/Index.cshtml", NewModel());

        Assert.Equal("Select an option", document.QuerySelector("label[for='SelectedOption']")?.TextContent.Trim());
        Assert.Equal("Manage News", document.QuerySelector("select[name='SelectedOption'] option[value='ManageNews']")?.TextContent.Trim());
        Assert.Equal("Select", document.QuerySelector("button[type='submit']")?.TextContent.Trim());
        Assert.Null(document.QuerySelector(".govuk-error-message"));
    }

    [Fact]
    public async Task Index_WithSelectedOptionError_RendersLinkedError()
    {
        const string error = "Please select an option.";
        IHtmlDocument document = await _hostFixture.RenderViewAsync(
            "/Views/Content/Index.cshtml", NewModel(),
            state => state.AddModelError(nameof(ContentIndexViewModel.SelectedOption), error));

        Assert.Contains(error, document.QuerySelector(".govuk-error-message")?.TextContent);
        Assert.NotNull(document.QuerySelector(".govuk-form-group--error select.govuk-select--error"));
        Assert.Contains("SelectedOption-error", document.QuerySelector("select[name='SelectedOption']")?.GetAttribute("aria-describedby"));
    }

    private static ContentIndexViewModel NewModel() => new()
    {
        Options = [new() { Value = ContentManagementOption.ManageNews, DisplayName = "Manage News" }]
    };
}
