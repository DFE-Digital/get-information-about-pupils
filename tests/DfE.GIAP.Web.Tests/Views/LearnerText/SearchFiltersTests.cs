using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using DfE.GIAP.Web.Features.Search.LegacyModels.Learner;
using DfE.GIAP.Web.ViewModels.Search;

namespace DfE.GIAP.Web.Tests.Views.LearnerText;

public sealed class SearchFiltersTests : IClassFixture<HostFixture>
{
    private readonly HostFixture _hostFixture;

    public SearchFiltersTests(HostFixture hostFixture) => _hostFixture = hostFixture;

    [Theory]
    [InlineData(true, 5)]
    [InlineData(false, 4)]
    public async Task SearchFilters_RenderSeparateAccessibleForms(bool showMiddleNames, int count)
    {
        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", NewModel(showMiddleNames));

        Assert.Equal(count, document.QuerySelectorAll(".govuk-accordion__section").Length);
        Assert.Equal(count, document.QuerySelectorAll(".govuk-accordion__section-content form").Length);
        Assert.Equal(count, document.QuerySelectorAll(".govuk-accordion__section-content .govuk-button").Length);
        Assert.Null(document.QuerySelector("[aria-labelledby*='filter--search']"));
        Assert.NotNull(document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobDay']"));
        Assert.NotNull(document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobMonth']"));
        Assert.NotNull(document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobYear']"));
        Assert.NotNull(document.QuerySelector("input[name='SelectedSexValues']"));
        Assert.NotNull(document.QuerySelector("button.app-button-as-link[name='surnameFilter']"));
    }

    [Fact]
    public async Task SearchFilters_LinkErrorsToInputs()
    {
        LearnerTextSearchViewModel model = NewModel(true);
        model.FilterErrors.SurnameError = true;
        model.FilterErrors.MiddlenameError = true;
        model.FilterErrors.ForenameError = true;
        model.FilterErrors.DobError = true;
        model.FilterErrors.DobErrorDayOnly = true;
        model.FilterErrors.SexError = true;

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        foreach (string name in new[] { "Surname", "Middlename", "Forename" })
        {
            IElement input = Assert.IsAssignableFrom<IElement>(document.QuerySelector($"input[name='SearchFilters.CustomFilterText.{name}']"));
            AssertErrorReference(document, input);
            Assert.NotNull(document.QuerySelector($"label[for='{input.Id}']"));
        }
        IElement dateGroup = Assert.IsAssignableFrom<IElement>(document.QuerySelector("fieldset[role='group']"));
        AssertErrorReference(document, dateGroup);
        foreach (string part in new[] { "DobDay", "DobMonth", "DobYear" })
            Assert.Contains("govuk-input--error", Assert.IsAssignableFrom<IElement>(document.QuerySelector($"input.govuk-date-input__input[name='SearchFilters.CustomFilterText.{part}']")).ClassList);
        AssertErrorReference(document, Assert.IsAssignableFrom<IElement>(document.QuerySelector(".govuk-checkboxes")?.ParentElement));
        Assert.Single(document.QuerySelectorAll("#date-error"));
    }

    private static void AssertErrorReference(IHtmlDocument document, IElement input)
    {
        string? describedBy = input.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrWhiteSpace(describedBy), input.OuterHtml);
        Assert.Contains(describedBy.Split(' '), id => document.GetElementById(id)?.ClassList.Contains("govuk-error-message") == true);
    }

    private static LearnerTextSearchViewModel NewModel(bool showMiddleNames) => new()
    {
        ShowMiddleNames = showMiddleNames,
        SearchText = "Smith",
        Filters =
        [
            new FilterData { Name = "SurnameLC", Items = [new() { Value = "Smith", Count = 2 }] },
            new FilterData { Name = "Sex", Items = [new() { Value = "Female", Count = 3 }] }
        ]
    };
}
