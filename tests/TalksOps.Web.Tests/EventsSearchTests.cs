using System.Net;
using System.Net.Http.Json;
using Bunit;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using TalksOps.ApiClient;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;
using TalksOps.Web.Components.Pages;

namespace TalksOps.Web.Tests;

public sealed class EventsSearchTests : BunitContext
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(205)]
    public void Search_ShowsAllMatchingEventsAcrossPages(int count)
    {
        using var handler = new SearchHandler(count);
        var component = this.RenderEvents(handler);
        component.WaitForAssertion(() => Assert.Equal(count, component.FindAll("tbody .event-name").Count));

        handler.Requests.Clear();
        component.Find("input[placeholder='Search events']").Change("Event");
        component.Find("input[placeholder='City or venue']").Change("Rome");
        component.Find(".filter-bar").Submit();

        component.WaitForAssertion(() => Assert.Equal(Math.Max(1, (count + 99) / 100), handler.Requests.Count));
        Assert.Equal(count, component.FindAll("tbody .event-name").Count);
        Assert.Equal(Enumerable.Range(1, Math.Max(1, (count + 99) / 100)), handler.Requests.Select(request => request.Page));
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal(DateTime.Today.Year.ToString(), request.Year);
            Assert.Equal("Event", request.Name);
            Assert.Equal("Rome", request.Location);
            Assert.Equal(100, request.PageSize);
        });
        if (count > 0)
        {
            Assert.Contains($"Event {count - 1:D3}", component.Markup);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Search_IncompleteLaterPageReportsErrorWithoutReplacingResults(bool emptyPage)
    {
        using var handler = new SearchHandler(101);
        var component = this.RenderEvents(handler);
        component.WaitForAssertion(() => Assert.Equal(101, component.FindAll("tbody .event-name").Count));
        handler.FailPage = 2;
        handler.ReturnEmptyPage = emptyPage;

        component.Find(".filter-bar").Submit();

        component.WaitForAssertion(() => Assert.Contains("Unable to load events.", component.Markup));
        Assert.Equal(101, component.FindAll("tbody .event-name").Count);
    }

    private IRenderedComponent<Events> RenderEvents(SearchHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://talksops.test/") };
        this.Services.AddSingleton<ITalksOpsApiClient>(new TalksOpsApiClient(httpClient, new TestUser()));
        return this.Render<Events>();
    }

    private sealed class TestUser : ICurrentUserContext
    {
        public string UserId => "test-user";
    }

    private sealed class SearchHandler(int count) : HttpMessageHandler
    {
        private readonly EventDto[] events = Enumerable.Range(0, count)
            .Select(index => new EventDto(Guid.NewGuid(), "test-user", $"Event {index:D3}", "Rome",
                new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 2), new Dictionary<string, decimal>()))
            .ToArray();

        public List<(int Page, int PageSize, string Year, string Name, string Location)> Requests { get; } = [];
        public int FailPage { get; set; }
        public bool ReturnEmptyPage { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/calendar")
            {
                return Task.FromResult(JsonResponse(Array.Empty<CalendarEventDto>()));
            }

            var query = QueryHelpers.ParseQuery(request.RequestUri.Query);
            var page = int.Parse(query["page"].ToString());
            var pageSize = int.Parse(query["pageSize"].ToString());
            this.Requests.Add((page, pageSize, query["year"].ToString(), query.GetValueOrDefault("name").ToString(), query.GetValueOrDefault("location").ToString()));
            if (page == this.FailPage && !this.ReturnEmptyPage)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            var items = page == this.FailPage ? [] : this.events.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
            return Task.FromResult(JsonResponse(new PagedResponse<EventDto>(items, page, pageSize, this.events.Length)));
        }

        private static HttpResponseMessage JsonResponse<T>(T value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
    }
}
