using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using TalksOps.ApiClient;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;
using TalksOps.Web.Components.Layout;
using TalksOps.Web.Components.Pages;

namespace TalksOps.Web.Tests;

public sealed class FeedbackCalendarTests : BunitContext
{
    [Fact]
    public void Navigation_ExposesCostManagementAfterFeedback()
    {
        var component = this.Render<NavMenu>();
        var links = component.FindAll(".primary-nav a");

        Assert.Equal(["/events", "/calendar", "/feedback", "/cost-management", "/import-export"],
            links.Select(link => link.GetAttribute("href")));
        Assert.Equal("Feedback", links[2].TextContent.Trim());
        Assert.Equal("Cost Management", links[3].TextContent.Trim());
    }

    [Fact]
    public void YearNavigation_RequestsEachSelectedYearOnceWithoutRowRequests()
    {
        var year = DateTime.Today.Year;
        using var handler = new CalendarHandler((requestedYear, _) =>
            Task.FromResult(Json([Item(requestedYear, 1, 5, "Session")])));
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Single(component.FindAll(".feedback-calendar-item")));
        Assert.Equal(year.ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent);

        component.Find("[aria-label='Previous year']").Click();
        component.WaitForAssertion(() => Assert.Equal((year - 1).ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));
        component.Find("[aria-label='Next year']").Click();
        component.WaitForAssertion(() => Assert.Equal((year).ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));
        component.Find("[aria-label='Next year']").Click();
        component.WaitForAssertion(() => Assert.Equal((year + 1).ToString(CultureInfo.InvariantCulture), component.Find(".year-control strong").TextContent));

        AssertRequests(handler, year, year - 1, year, year + 1);
    }

    [Fact]
    public void Items_ShowMonthsDatesSummariesAndManagementLinks()
    {
        var year = DateTime.Today.Year;
        var eventId = Guid.NewGuid();
        var first = Item(year, 1, 5, "First session") with
        {
            EventId = eventId, EventName = "Shared event", FeedbackCount = 12, CommentCount = 3,
            AverageSessionRating = 7.5, AverageSpeakerRating = 9.0
        };
        var second = Item(year, 1, 5, "Second session") with { EventId = eventId, EventName = "Shared event" };
        var spanning = Item(year, 1, 31, "Across months") with { EndDate = new DateOnly(year, 2, 2) };
        var february = Item(year, 2, 7, "February session");
        using var handler = new CalendarHandler((_, _) => Task.FromResult(Json([first, second, spanning, february])));
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Equal(4, component.FindAll(".feedback-calendar-item").Count));

        var months = component.FindAll(".calendar-month");
        Assert.Equal(12, months.Count);
        Assert.Equal(Enumerable.Range(1, 12).Select(CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName),
            months.Select(month => month.QuerySelector("h2")!.TextContent.Trim()));
        Assert.Equal(["First session", "Second session", "Across months"],
            months[0].QuerySelectorAll(".feedback-calendar-item h3").Select(heading => heading.TextContent.Trim()));
        Assert.Equal(["February session"],
            months[1].QuerySelectorAll(".feedback-calendar-item h3").Select(heading => heading.TextContent.Trim()));
        Assert.All(months.Skip(2), month =>
        {
            Assert.Empty(month.QuerySelectorAll(".feedback-calendar-item"));
            Assert.Equal("No feedback", month.QuerySelector(".month-empty")!.TextContent.Trim());
        });

        var cards = component.FindAll(".feedback-calendar-item");
        Assert.Equal("Jan 5", cards[0].QuerySelector(".calendar-date")!.TextContent.Trim());
        Assert.Equal("Jan 31 - Feb 2", cards[2].QuerySelector(".calendar-date")!.TextContent.Trim());
        Assert.Single(cards, card => card.QuerySelector("h3")!.TextContent.Trim() == "Across months");
        Assert.Equal("Shared event", cards[0].QuerySelector(".feedback-calendar-title p")!.TextContent.Trim());
        Assert.Equal("Shared event", cards[1].QuerySelector(".feedback-calendar-title p")!.TextContent.Trim());
        var boxes = cards[0].QuerySelectorAll(".feedback-summary > div");
        Assert.Equal(3, boxes.Length);
        Assert.Equal(["Feedback count", "With comments"], boxes[0].QuerySelectorAll("dt").Select(element => element.TextContent.Trim()));
        Assert.Equal(["12", "3"], boxes[0].QuerySelectorAll("dd").Select(element => element.TextContent.Trim()));
        Assert.Equal("7.5", boxes[1].QuerySelector("dd")!.TextContent.Trim());
        Assert.Equal("9.0", boxes[2].QuerySelector("dd")!.TextContent.Trim());
        Assert.Equal("Session average (out of 10)", boxes[1].QuerySelector("dt")!.TextContent.Trim());
        Assert.Equal("Speaker average (out of 10)", boxes[2].QuerySelector("dt")!.TextContent.Trim());
        Assert.All(cards, card => Assert.Equal(3, card.QuerySelectorAll(".feedback-summary > div").Length));
        foreach (var (card, item) in cards.Zip(new[] { first, second, spanning, february }))
        {
            Assert.Equal($"/events/{item.EventId:D}/proposals/{item.ProposalId:D}/feedback",
                card.QuerySelector(".feedback-management-link")!.GetAttribute("href"));
        }

        AssertRequests(handler, year);
    }

    [Fact]
    public void EmptyYear_ShowsOnlyAnnualEmptyState()
    {
        var year = DateTime.Today.Year;
        using var handler = new CalendarHandler((_, _) => Task.FromResult(Json([])));
        var component = this.RenderCalendar(handler);

        component.WaitForAssertion(() => Assert.Contains($"No feedback in {year}", component.Find("[role=status]").TextContent));
        Assert.Single(component.FindAll("[role=status]"));
        Assert.Empty(component.FindAll(".calendar-month, .month-empty, .feedback-calendar-item, [role=alert]"));
        AssertRequests(handler, year);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutOfOrderResponses_DoNotReplaceCurrentYearOrItsLoadingState(bool staleFailure)
    {
        var year = DateTime.Today.Year;
        var staleResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var currentResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lateResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new CalendarHandler((_, index) => index switch
        {
            0 => Task.FromResult(Json([Item(year, 1, 1, "Initial year")])),
            1 => staleResponse.Task,
            2 => currentResponse.Task,
            3 => lateResponse.Task,
            _ => Task.FromResult(Json([Item(year + 4, 5, 1, "Newest year")]))
        });
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Contains("Initial year", component.Markup));
        var staleClick = component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Equal(2, handler.Requests.Count));
        var currentClick = component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Equal(3, handler.Requests.Count));

        staleResponse.SetResult(staleFailure
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json([Item(year + 1, 2, 1, "Old year")]));
        await staleClick;
        component.WaitForAssertion(() => Assert.Contains("Loading feedback", component.Find("[role=status]").TextContent));
        Assert.DoesNotContain("Old year", component.Markup);
        Assert.DoesNotContain("Initial year", component.Markup);
        Assert.DoesNotContain("No feedback in", component.Markup);
        Assert.Empty(component.FindAll("[role=alert]"));

        currentResponse.SetResult(Json([Item(year + 2, 3, 1, "Current year")]));
        await currentClick;
        component.WaitForAssertion(() => Assert.Contains("Current year", component.Markup));
        var lateClick = component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Equal(4, handler.Requests.Count));
        await component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Contains("Newest year", component.Markup));
        lateResponse.SetResult(Json([Item(year + 3, 4, 1, "Middle year")]));
        await lateClick;
        component.WaitForAssertion(() => Assert.Contains("Newest year", component.Markup));
        Assert.DoesNotContain("Middle year", component.Markup);
        Assert.DoesNotContain("Old year", component.Markup);
        Assert.DoesNotContain("No feedback in", component.Markup);
        Assert.Empty(component.FindAll("[role=alert]"));
        AssertRequests(handler, year, year + 1, year + 2, year + 3, year + 4);
    }

    [Fact]
    public async Task FailureAndRetry_KeepErrorAndLoadingDistinctFromEmptyOrPreviousYear()
    {
        var year = DateTime.Today.Year;
        var retryResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new CalendarHandler((requestedYear, index) => index switch
        {
            0 => Task.FromResult(Json([Item(requestedYear, 1, 1, "Previous year data")])),
            1 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            _ => retryResponse.Task
        });
        var component = this.RenderCalendar(handler);
        component.WaitForAssertion(() => Assert.Contains("Previous year data", component.Markup));
        await component.Find("[aria-label='Next year']").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Contains("Unable to load feedback", component.Find("[role=alert]").TextContent));
        Assert.DoesNotContain("Previous year data", component.Markup);
        Assert.DoesNotContain("No feedback in", component.Markup);

        var retry = component.FindAll("button").Single(button => button.TextContent.Trim() == "Retry").ClickAsync(new MouseEventArgs());
        component.WaitForAssertion(() => Assert.Contains("Loading feedback", component.Find("[role=status]").TextContent));
        Assert.DoesNotContain("Previous year data", component.Markup);
        Assert.DoesNotContain("No feedback in", component.Markup);
        retryResponse.SetResult(Json([Item(year + 1, 2, 1, "Retried year data")]));
        await retry;
        component.WaitForAssertion(() => Assert.Contains("Retried year data", component.Markup));
        Assert.Empty(component.FindAll("[role=alert]"));
        Assert.DoesNotContain("Previous year data", component.Markup);
        AssertRequests(handler, year, year + 1, year + 1);
    }

    private IRenderedComponent<FeedbackCalendar> RenderCalendar(CalendarHandler handler)
    {
        var client = new HttpClient(handler) { BaseAddress = new Uri("https://talksops.test/") };
        this.Services.AddSingleton<ITalksOpsApiClient>(new TalksOpsApiClient(client, new TestUser()));
        return this.Render<FeedbackCalendar>();
    }

    private static FeedbackCalendarItemDto Item(int year, int month, int day, string title) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Event", title, new DateOnly(year, month, day),
            new DateOnly(year, month, day), 1, 0, 8, 9);

    private static HttpResponseMessage Json(FeedbackCalendarItemDto[] items) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(items) };

    private static void AssertRequests(CalendarHandler handler, params int[] years)
    {
        var requests = handler.Requests.ToArray();
        Assert.Equal(years.Length, requests.Length);
        for (var index = 0; index < years.Length; index++)
        {
            Assert.Equal(HttpMethod.Get, requests[index].Method);
            Assert.Equal("/api/calendar/feedback", requests[index].Uri.AbsolutePath);
            var query = QueryHelpers.ParseQuery(requests[index].Uri.Query);
            Assert.Equal(years[index].ToString(CultureInfo.InvariantCulture), query["year"].ToString());
            Assert.Equal("test-user", query["userId"].ToString());
        }
    }

    private sealed class TestUser : ICurrentUserContext
    {
        public string UserId => "test-user";
    }

    private sealed class CalendarHandler(Func<int, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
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
