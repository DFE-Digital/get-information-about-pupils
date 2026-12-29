using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using DfE.GIAP.Web.Features.Search.LegacyModels;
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
        foreach (string part in new[] { "DobDay", "DobMonth", "DobYear" })
        {
            IElement input = Assert.IsType<IElement>(document.QuerySelector($"input.govuk-date-input__input[name='SearchFilters.CustomFilterText.{part}']"), exactMatch: false);
            Assert.Null(input.GetAttribute("value"));
        }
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
            IElement input = Assert.IsType<IElement>(document.QuerySelector($"input[name='SearchFilters.CustomFilterText.{name}']"), exactMatch: false);
            AssertErrorReference(document, input);
            Assert.NotNull(document.QuerySelector($"label[for='{input.Id}']"));
        }
        IElement dateGroup = Assert.IsType<IElement>(document.QuerySelector("fieldset[role='group']"), exactMatch: false);
        AssertErrorReference(document, dateGroup);
        foreach (string part in new[] { "DobDay", "DobMonth", "DobYear" })
            Assert.Contains("govuk-input--error", Assert.IsType<IElement>(document.QuerySelector($"input.govuk-date-input__input[name='SearchFilters.CustomFilterText.{part}']"), exactMatch: false).ClassList);
        AssertErrorReference(document, Assert.IsType<IElement>(document.QuerySelector(".govuk-checkboxes")?.ParentElement, exactMatch: false));
        Assert.Single(document.QuerySelectorAll("#date-error"));
    }

    [Theory]
    [InlineData(nameof(FilterErrors.DobErrorEmpty), "Enter the date of birth")]
    [InlineData(nameof(FilterErrors.DobErrorDayOnly), "You cannot filter by day only")]
    [InlineData(nameof(FilterErrors.DobErrorMonthOnly), "You cannot filter by month only")]
    [InlineData(nameof(FilterErrors.DayOutOfRange), "Enter a day between 1 and 31")]
    [InlineData(nameof(FilterErrors.DobErrorNoMonth), "You cannot filter by day and year")]
    [InlineData(nameof(FilterErrors.DobErrorDayMonthOnly), "You cannot filter by day and month")]
    [InlineData(nameof(FilterErrors.YearLimitHigh), "Enter a year older than 3 years")]
    [InlineData(nameof(FilterErrors.YearLimitLow), "Enter a year on or after 1972")]
    [InlineData(nameof(FilterErrors.MonthOutOfRange), "Enter a month between 1 and 12")]
    [InlineData(nameof(FilterErrors.InvalidDob), "Enter a real date of birth")]
    public async Task DateFilter_ShowsTheApplicableError(string error, string expectedMessage)
    {
        LearnerTextSearchViewModel model = NewModel(true);
        model.FilterErrors.DobError = true;
        typeof(FilterErrors).GetProperty(error)!.SetValue(model.FilterErrors, true);

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        IElement dateGroup = Assert.IsType<IElement>(document.QuerySelector("fieldset[role='group']"), exactMatch: false);
        AssertErrorReference(document, dateGroup);
        Assert.Contains(expectedMessage, Assert.Single(document.QuerySelectorAll("#date-error")).TextContent);
    }

    [Theory]
    [InlineData("SurnameLC", "surnameFilter")]
    [InlineData("MiddlenamesLC", "middlenameFilter")]
    [InlineData("ForenameLC", "forenameFilter")]
    public async Task NameFilter_WithManyFacets_AsksToNarrowTheSearch(string filterName, string buttonName)
    {
        LearnerTextSearchViewModel model = NewModel(true);
        model.Filters.Single(filter => filter.Name == filterName).Items =
            Enumerable.Range(0, 25).Select(i => new FilterDataItem { Value = $"name{i}", Count = 1 }).ToList();

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        Assert.Contains("Results are greater than 25. Please narrow your search.", document.QuerySelector(".govuk-inset-text")?.TextContent);
        Assert.Null(document.QuerySelector($"button[name='{buttonName}']"));
    }

    [Fact]
    public async Task SexFilter_RendersEachAvailableValue()
    {
        LearnerTextSearchViewModel model = NewModel(false);
        model.Filters.Single(filter => filter.Name == "Sex").Items.Add(new FilterDataItem { Value = "Male", Count = 4 });

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        IHtmlCollection<IElement> checkboxes = document.QuerySelectorAll("input.govuk-checkboxes__input[name='SelectedSexValues']");
        Assert.Equal(new[] { "F", "M" }, checkboxes.Select(checkbox => checkbox.GetAttribute("value")));
    }

    [Fact]
    public async Task DateFilter_RetainsEnteredDateParts()
    {
        LearnerTextSearchViewModel model = NewModel(false);
        model.SearchFilters.CustomFilterText.DobDay = 12;
        model.SearchFilters.CustomFilterText.DobMonth = 6;
        model.SearchFilters.CustomFilterText.DobYear = 2015;

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        Assert.Equal("12", document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobDay']")?.GetAttribute("value"));
        Assert.Equal("6", document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobMonth']")?.GetAttribute("value"));
        Assert.Equal("2015", document.QuerySelector("input.govuk-date-input__input[name='SearchFilters.CustomFilterText.DobYear']")?.GetAttribute("value"));
    }

    [Fact]
    public async Task SearchFilters_RenderWithoutAvailableFacets()
    {
        LearnerTextSearchViewModel model = NewModel(true);
        model.Filters = [];

        IHtmlDocument document = await _hostFixture.RenderViewAsync("/Views/Shared/LearnerText/_SearchFilters.cshtml", model);

        Assert.Equal(5, document.QuerySelectorAll(".govuk-accordion__section-content form").Length);
        Assert.Empty(document.QuerySelectorAll("button.app-button-as-link, input.govuk-checkboxes__input"));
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
            new FilterData { Name = "MiddlenamesLC", Items = [new() { Value = "Anne", Count = 1 }] },
            new FilterData { Name = "ForenameLC", Items = [new() { Value = "Jane", Count = 2 }] },
            new FilterData { Name = "Sex", Items = [new() { Value = "Female", Count = 3 }] }
        ]
    };
}
