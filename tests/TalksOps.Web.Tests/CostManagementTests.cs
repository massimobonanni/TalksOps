using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using TalksOps.ApiClient;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;
using TalksOps.Web.Components.Pages;

namespace TalksOps.Web.Tests;

public sealed class CostManagementTests : BunitContext
{
    [Fact]
    public void YearNavigation_RequestsSelectedYearOnceWithoutDetailRequests()
    {
        var year = DateTime.Today.Year;
        using var handler = new CostHandler((requestedYear, _) =>
            Task.FromResult(Json([Item(requestedYear, 1, 5, "Event", new Dictionary<string, decimal> { ["Hotel"] = 25m }, 25m)])));
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Single(component.FindAll(".cost-calendar-item")));
        Assert.Equal(year.ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent);

        component.Find("[aria-label='Previous year']").Click();
        component.WaitForAssertion(() => Assert.Equal((year - 1).ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));
        component.Find("[aria-label='Next year']").Click();
        component.WaitForAssertion(() => Assert.Equal(year.ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));
        component.Find("[aria-label='Next year']").Click();
        component.WaitForAssertion(() => Assert.Equal((year + 1).ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));

        AssertRequests(handler, year, year - 1, year, year + 1);
    }

    [Fact]
    public void Items_ShowMonthsInOrderAndRenderOneCurrencyFreeCardInStartMonth()
    {
        var year = DateTime.Today.Year;
        var spansMonths = Item(year, 1, 31, "Across months",
            new Dictionary<string, decimal> { ["Hotel"] = 10.105m, ["Travel"] = 0m }, 10.105m) with
        {
            EndDate = new DateOnly(year, 2, 2)
        };
        var january = Item(year, 1, 5, "January event",
            new Dictionary<string, decimal> { ["Venue"] = 1200m }, 1200m);
        var zero = Item(year, 3, 1, "Zero cost event",
            new Dictionary<string, decimal> { ["Registration"] = 0m }, 0m);
        using var handler = new CostHandler((_, _) => Task.FromResult(Json([january, spansMonths, zero])));
        var component = this.RenderCalendar(handler);

        component.WaitForAssertion(() => Assert.Equal(3, component.FindAll(".cost-calendar-item").Count));

        var months = component.FindAll(".calendar-month");
        Assert.Equal(12, months.Count);
        Assert.Equal(Enumerable.Range(1, 12).Select(CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName),
            months.Select(month => month.QuerySelector("h2")!.TextContent.Trim()));
        Assert.Equal(["January event", "Across months"],
            months[0].QuerySelectorAll(".cost-calendar-item h3").Select(heading => heading.TextContent.Trim()));
        Assert.Empty(months[1].QuerySelectorAll(".cost-calendar-item"));
        Assert.Equal("No costs", months[1].QuerySelector(".month-empty")!.TextContent.Trim());
        Assert.Equal("Zero cost event", months[2].QuerySelector(".cost-calendar-item h3")!.TextContent.Trim());
        Assert.All(months.Skip(3), month => Assert.Equal("No costs", month.QuerySelector(".month-empty")!.TextContent.Trim()));

        var card = Assert.Single(component.FindAll(".cost-calendar-item"),
            item => item.QuerySelector("h3")!.TextContent.Trim() == "Across months");
        Assert.Equal("Jan 31 – Feb 2", card.QuerySelector(".calendar-date")!.TextContent.Trim());
        Assert.Equal("Total", card.QuerySelector(".cost-calendar-total dt")!.TextContent.Trim());
        Assert.Equal("10.11", card.QuerySelector(".cost-calendar-total dd")!.TextContent.Trim());
        Assert.Equal(["Hotel", "Travel"], card.QuerySelectorAll(".cost-calendar-costs li .cost-calendar-category")
            .Select(label => label.TextContent.Trim()));
        Assert.Equal(["10.11", "0.00"], card.QuerySelectorAll(".cost-calendar-costs li .cost-calendar-amount")
            .Select(amount => amount.TextContent.Trim()));
        var zeroCard = Assert.Single(component.FindAll(".cost-calendar-item"),
            item => item.QuerySelector("h3")!.TextContent.Trim() == "Zero cost event");
        Assert.Equal("0.00", zeroCard.QuerySelector(".cost-calendar-total dd")!.TextContent.Trim());
        Assert.Equal("0.00", zeroCard.QuerySelector(".cost-calendar-costs li .cost-calendar-amount")!.TextContent.Trim());
        var summary = component.Find(".cost-calendar-summary");
        Assert.Equal("Summary", summary.QuerySelector("h2")!.TextContent.Trim());
        Assert.Equal("Annual totals", summary.QuerySelector("h3")!.TextContent.Trim());
        Assert.Equal(["10.11", "0.00", "0.00", "1200.00"],
            summary.QuerySelectorAll(".cost-calendar-costs li .cost-calendar-amount")
                .Select(amount => amount.TextContent.Trim()));
        Assert.Equal("1210.11", summary.QuerySelector(".cost-calendar-total dd")!.TextContent.Trim());
        Assert.DoesNotContain("cost-calendar-chart-alternative", component.Markup);
        Assert.DoesNotContain("$", component.Markup);
        Assert.DoesNotContain("€", component.Markup);
        Assert.DoesNotContain("USD", component.Markup);
        AssertRequests(handler, year);
    }

    [Fact]
    public void EmptyYear_ShowsOnlyAnnualEmptyState()
    {
        var year = DateTime.Today.Year;
        using var handler = new CostHandler((_, _) => Task.FromResult(Json([])));
        var component = this.RenderCalendar(handler);

        component.WaitForAssertion(() => Assert.Contains($"No costs recorded in {year}", component.Find("[role=status]").TextContent));
        Assert.Single(component.FindAll("[role=status]"));
        Assert.Empty(component.FindAll(".calendar-month, .month-empty, .cost-calendar-item, .cost-calendar-chart-region, [role=alert]"));
        AssertRequests(handler, year);
    }

    [Fact]
    public void ChartRenderingFailure_ShowsChartErrorAndKeepsMonthlyDetailsAvailable()
    {
        var year = DateTime.Today.Year;
        using var handler = new CostHandler((requestedYear, _) =>
            Task.FromResult(Json([Item(requestedYear, 1, 5, "Retained event", new Dictionary<string, decimal> { ["Hotel"] = 25m }, 25m)])));
        var component = this.RenderCalendar(handler, chartFails: true);

        component.WaitForAssertion(() =>
            Assert.Contains("Unable to render the chart", component.Find("[role=alert]").TextContent));

        Assert.Contains("Retained event", component.Find("#cost-calendar-details").TextContent);
        Assert.Contains("25.00", component.Find("#cost-calendar-details").TextContent);
        Assert.Empty(component.FindAll(".empty-state"));
        Assert.DoesNotContain("Unable to load costs", component.Markup);
        Assert.Equal(year.ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent);
        AssertRequests(handler, year);
    }

    [Fact]
    public void ChartLegend_UsesSharedCategoryColorsAndLinksToTextDetails()
    {
        var year = DateTime.Today.Year;
        var item = Item(year, 1, 5, "Legend event",
            new Dictionary<string, decimal> { ["Hotel"] = 10.105m, ["Total"] = 3.005m }, 13.11m);
        using var handler = new CostHandler((_, _) => Task.FromResult(Json([item])));
        var component = this.RenderCalendar(handler);
        var presentation = CostCalendarPresentation.Create([item]);

        component.WaitForAssertion(() => Assert.Equal(2, component.FindAll(".cost-calendar-legend li").Count));

        var legend = component.FindAll(".cost-calendar-legend li");
        foreach (var category in presentation.Categories)
        {
            var expectedLabel = category.Name == "Total" ? "Total (category)" : category.Name;
            var entry = Assert.Single(legend, item => item.TextContent.Trim() == expectedLabel);
            Assert.Contains(category.Color, entry.QuerySelector(".cost-calendar-legend-swatch")!.GetAttribute("style"));
        }

        Assert.Equal("cost-calendar-details", component.Find(".cost-calendar-months").GetAttribute("id"));
        Assert.Equal(["Hotel", "Total"], component.FindAll(".cost-calendar-months .cost-calendar-costs li .cost-calendar-category")
            .Select(label => label.TextContent.Trim()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutOfOrderResponses_DoNotReplaceCurrentDataErrorOrLoadingState(bool staleFailure)
    {
        var year = DateTime.Today.Year;
        var staleResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var currentResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new CostHandler((requestedYear, index) => index switch
        {
            0 => Task.FromResult(Json([Item(requestedYear, 1, 1, "Initial year", new Dictionary<string, decimal> { ["Hotel"] = 1m }, 1m)])),
            1 => staleResponse.Task,
            2 => currentResponse.Task,
            _ => Task.FromResult(Json([Item(requestedYear, 1, 1, "Unexpected year", new Dictionary<string, decimal>(), 0m)]))
        });
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Contains("Initial year", component.Markup));
        var staleClick = component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Equal(2, handler.Requests.Count));
        var currentClick = component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Equal(3, handler.Requests.Count));

        staleResponse.SetResult(staleFailure
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json([Item(year + 1, 2, 1, "Stale year", new Dictionary<string, decimal> { ["Hotel"] = 2m }, 2m)]));
        await staleClick;
        component.WaitForAssertion(() => Assert.Contains("Loading costs", component.Find("[role=status]").TextContent));
        Assert.DoesNotContain("Stale year", component.Markup);
        Assert.DoesNotContain("Initial year", component.Markup);
        Assert.DoesNotContain("Unable to load costs", component.Markup);
        Assert.DoesNotContain("No costs recorded in", component.Markup);

        currentResponse.SetResult(Json([Item(year + 2, 3, 1, "Current year", new Dictionary<string, decimal> { ["Hotel"] = 3m }, 3m)]));
        await currentClick;
        component.WaitForAssertion(() => Assert.Contains("Current year", component.Markup));
        Assert.Empty(component.FindAll("[role=alert]"));
        AssertRequests(handler, year, year + 1, year + 2);
    }

    [Fact]
    public async Task FailureAndRetry_KeepErrorAndLoadingDistinctFromPreviousYearData()
    {
        var year = DateTime.Today.Year;
        var retryResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new CostHandler((requestedYear, index) => index switch
        {
            0 => Task.FromResult(Json([Item(requestedYear, 1, 1, "Previous year data", new Dictionary<string, decimal> { ["Hotel"] = 1m }, 1m)])),
            1 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            _ => retryResponse.Task
        });
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Contains("Previous year data", component.Markup));
        await component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Contains($"Unable to load costs for {year + 1}", component.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("Previous year data", component.Markup);
        Assert.DoesNotContain("No costs recorded in", component.Markup);

        var retry = component.FindAll("button").Single(button => button.TextContent.Trim() == "Retry")
            .ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Contains("Loading costs", component.Find("[role=status]").TextContent));
        Assert.DoesNotContain("Previous year data", component.Markup);
        Assert.DoesNotContain("No costs recorded in", component.Markup);
        retryResponse.SetResult(Json([Item(year + 1, 2, 1, "Retried year data", new Dictionary<string, decimal> { ["Hotel"] = 2m }, 2m)]));
        await retry;
        component.WaitForAssertion(() => Assert.Contains("Retried year data", component.Markup));
        Assert.Empty(component.FindAll("[role=alert]"));
        AssertRequests(handler, year, year + 1, year + 1);
    }

    private IRenderedComponent<CostManagement> RenderCalendar(CostHandler handler, bool chartFails = false)
    {
        var module = this.JSInterop.SetupModule(_ => true);
        var renderChart = module.SetupVoid("renderCostChart", _ => true);
        if (chartFails)
        {
            renderChart.SetException(new JSException("Synthetic chart failure."));
        }
        else
        {
            renderChart.SetVoidResult();
        }

        module.SetupVoid("disposeAllCostCharts", _ => true).SetVoidResult();
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://talksops.test/") };
        this.Services.AddSingleton<ITalksOpsApiClient>(new TalksOpsApiClient(client, new TestUser()));
        return this.Render<CostManagement>();
    }

    private static CostCalendarItemDto Item(
        int year, int month, int day, string title, IReadOnlyDictionary<string, decimal> costs, decimal total) =>
        new(Guid.NewGuid(), title, new DateOnly(year, month, day), new DateOnly(year, month, day), costs, total);

    private static HttpResponseMessage Json(CostCalendarItemDto[] items) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(items) };

    private static void AssertRequests(CostHandler handler, params int[] years)
    {
        var requests = handler.Requests.ToArray();
        Assert.Equal(years.Length, requests.Length);
        for (var index = 0; index < years.Length; index++)
        {
            Assert.Equal(HttpMethod.Get, requests[index].Method);
            Assert.Equal("/api/calendar/costs", requests[index].Uri.AbsolutePath);
            var query = QueryHelpers.ParseQuery(requests[index].Uri.Query);
            Assert.Equal(years[index].ToString(CultureInfo.InvariantCulture), query["year"].ToString());
            Assert.Equal("test-user", query["userId"].ToString());
        }
    }

    private sealed class TestUser : ICurrentUserContext
    {
        public string UserId => "test-user";
    }

    private sealed class CostHandler(Func<int, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        private int requestIndex = -1;
        public ConcurrentQueue<(HttpMethod Method, Uri Uri)> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            this.Requests.Enqueue((request.Method, uri));
            var query = QueryHelpers.ParseQuery(uri.Query);
            var year = int.Parse(query["year"].ToString(), CultureInfo.InvariantCulture);
            return respond(year, Interlocked.Increment(ref this.requestIndex));
        }
    }
}
