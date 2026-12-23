using AngleSharp.Html.Dom;
using DfE.GIAP.Web.Features.MyPupils.Controllers.GetMyPupils;
using DfE.GIAP.Web.Tests.Features.MyPupils.TestDoubles;

namespace DfE.GIAP.Web.Tests.Views.MyPupilList;

public sealed class IndexTests : IClassFixture<HostFixture>
{
    private readonly HostFixture _hostFixture;

    public IndexTests(HostFixture hostFixture) => _hostFixture = hostFixture;

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 4)]
    public async Task Pagination_UsesActualCurrentPage(int currentPage, int nextPage)
    {
        MyPupilsViewModel model = new()
        {
            PageNumber = currentPage,
            CurrentPageOfPupils = MyPupilsPresentationPupilModelsTestDoubles.Generate(20)
        };

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/MyPupilList/Index.cshtml", model);

        Assert.Equal($"Page {currentPage}", document.QuerySelector(".govuk-pagination__item--current a")?.GetAttribute("aria-label"));
        Assert.Contains($"pageNumber={nextPage}", document.QuerySelector(".govuk-pagination__next a")?.GetAttribute("href"));
        Assert.Equal(20, document.QuerySelectorAll(".govuk-table__body .govuk-table__row").Length);
    }

    [Fact]
    public async Task StatusMessages_UseGovUkComponents()
    {
        MyPupilsViewModel model = new()
        {
            IsDeleteSuccessful = true,
            Error = "Select a pupil",
            CurrentPageOfPupils = MyPupilsPresentationPupilModelsTestDoubles.Generate(1)
        };

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/MyPupilList/Index.cshtml", model);

        Assert.NotNull(document.QuerySelector(".govuk-notification-banner--success"));
        Assert.Contains("Select a pupil", document.QuerySelector(".govuk-error-summary__list a")?.TextContent);
    }
}
