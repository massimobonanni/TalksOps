using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;
using TalksOps.Core.Domain;
using TalksOps.Functions;

namespace TalksOps.Functions.Tests;

public sealed class CalendarFunctionTests
{
    [Theory]
    [InlineData(nameof(CalendarFunction.GetCalendar), "calendar")]
    [InlineData(nameof(CalendarFunction.GetFeedbackCalendar), "calendar/feedback")]
    [InlineData(nameof(CalendarFunction.GetCostCalendar), "calendar/costs")]
    public void Triggers_DeclareFunctionAuthorizationAndExactRoute(string method, string route)
    {
        var trigger = typeof(CalendarFunction).GetMethod(method)!.GetParameters()[0]
            .GetCustomAttribute<HttpTriggerAttribute>()!;

        Assert.Equal(AuthorizationLevel.Function, trigger.AuthLevel);
        Assert.Equal(route, trigger.Route);
        Assert.NotNull(trigger.Methods);
        Assert.Equal(["get"], trigger.Methods);
        Assert.Equal(method, typeof(CalendarFunction).GetMethod(method)!
            .GetCustomAttribute<FunctionAttribute>()!.Name);
    }

    [Theory]
    [InlineData(null, "2026")]
    [InlineData("", "2026")]
    [InlineData("  ", "2026")]
    [InlineData("speaker", null)]
    [InlineData("speaker", "")]
    [InlineData("speaker", "invalid")]
    [InlineData("speaker", "0")]
    [InlineData("speaker", "-1")]
    [InlineData("speaker", "10000")]
    public async Task GetCostCalendar_RejectsInvalidInputBeforeSearching(string? userId, string? year)
    {
        using var fixture = new Fixture();

        var result = await fixture.Function.GetCostCalendar(Request(userId, year), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(fixture.Events.SearchCalls);
    }

    [Theory]
    [InlineData("speaker", 1)]
    [InlineData("other-speaker", 2)]
    public async Task GetCostCalendar_ReturnsOnlyCurrentOwnerCostsAndOriginalPayload(string userId, int eventId)
    {
        using var fixture = new Fixture();
        var costs = new Dictionary<string, decimal>
        {
            ["Hotel"] = 10.10m,
            [" hotel "] = 2.34m,
            ["Travel"] = 3.005m
        };
        var first = CreateEvent(1, "Speaker event", "2026-03-10", "2026-03-11", "speaker") with
        {
            Costs = costs,
            Notes = "Private notes"
        };
        var second = first with
        {
            Id = CreateEvent(2, "Other", "2026-03-10", "2026-03-11", "other-speaker").Id,
            Name = "Other event",
            OwnerId = "other-speaker"
        };
        fixture.Events.Values.AddRange([first, second]);

        var result = await fixture.Function.GetCostCalendar(Request($" {userId} ", "2026"), default);

        var item = Assert.Single(Assert.IsType<CostCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value));
        var expected = eventId == 1 ? first : second;
        Assert.Equal(expected.Id, item.EventId);
        Assert.Equal(expected.Name, item.EventName);
        Assert.Equal(expected.StartDate, item.StartDate);
        Assert.Equal(expected.EndDate, item.EndDate);
        Assert.Equal(costs, item.Costs);
        Assert.Equal(15.445m, item.TotalCosts);
        Assert.Equal(userId, Assert.Single(fixture.Events.SearchCalls).UserId);
        Assert.Empty(fixture.Proposals.EventCalls);
        Assert.Empty(fixture.Feedback.SummaryCalls);
        Assert.Equal(0, fixture.Feedback.SettingsReads);
    }

    [Fact]
    public async Task GetCostCalendar_ExcludesMissingCostsButIncludesAZeroEntry()
    {
        using var fixture = new Fixture();
        fixture.Events.Values.Add(CreateEvent(1, "No costs", "2026-04-04", "2026-04-05", "speaker"));

        var emptyResult = await fixture.Function.GetCostCalendar(Request("speaker", "2026"), default);

        Assert.Empty(Assert.IsType<CostCalendarItemDto[]>(Assert.IsType<OkObjectResult>(emptyResult).Value));
        var zero = CreateEvent(2, "Zero cost", "2026-04-04", "2026-04-05", "speaker") with
        {
            Costs = new Dictionary<string, decimal> { ["Travel"] = 0m }
        };
        fixture.Events.Values.Add(zero);

        var result = await fixture.Function.GetCostCalendar(Request("speaker", "2026"), default);

        var item = Assert.Single(Assert.IsType<CostCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value));
        Assert.Equal(zero.Id, item.EventId);
        Assert.Equal(0m, Assert.Single(item.Costs).Value);
        Assert.Equal(0m, item.TotalCosts);
    }

    [Fact]
    public async Task GetCostCalendar_UsesStartYearWhileGetCalendarKeepsOverlappingEvents()
    {
        using var fixture = new Fixture();
        var costs = new Dictionary<string, decimal> { ["Hotel"] = 1m };
        var priorStart = CreateEvent(1, "Prior start", "2025-12-31", "2026-01-02", "speaker") with { Costs = costs };
        var currentStart = CreateEvent(2, "Current start", "2026-12-31", "2027-01-02", "speaker") with { Costs = costs };
        fixture.Events.Values.AddRange([priorStart, currentStart]);

        var costResult = await fixture.Function.GetCostCalendar(Request("speaker", "2026"), default);

        var item = Assert.Single(Assert.IsType<CostCalendarItemDto[]>(Assert.IsType<OkObjectResult>(costResult).Value));
        Assert.Equal(currentStart.Id, item.EventId);
        Assert.Equal(currentStart.StartDate, item.StartDate);
        Assert.Equal(currentStart.EndDate, item.EndDate);
        Assert.Empty(fixture.Proposals.EventCalls);
        Assert.Empty(fixture.Feedback.SummaryCalls);

        var calendarResult = await fixture.Function.GetCalendar(Request("speaker", "2026"), default);

        Assert.Equal([priorStart.Id, currentStart.Id],
            Assert.IsType<List<CalendarEventDto>>(Assert.IsType<OkObjectResult>(calendarResult).Value)
                .Select(value => value.EventId));
    }

    [Fact]
    public async Task GetCostCalendar_ContinuesPaginationWhenNoFirstPageEventPassesFilters()
    {
        using var fixture = new Fixture();
        for (var index = 1; index <= 100; index++)
        {
            fixture.Events.Values.Add(index <= 50
                ? CreateEvent(index, "Prior-year cost", "2025-12-31", "2026-01-02", "speaker") with
                {
                    Costs = new Dictionary<string, decimal> { ["Hotel"] = 10m }
                }
                : CreateEvent(index, "No costs", "2026-01-02", "2026-01-03", "speaker"));
        }

        var included = CreateEvent(101, "With costs", "2026-12-31", "2027-01-02", "speaker") with
        {
            Costs = new Dictionary<string, decimal> { ["Hotel"] = 10m }
        };
        fixture.Events.Values.Add(included);
        using var cancellation = new CancellationTokenSource();

        var result = await fixture.Function.GetCostCalendar(Request("speaker", "2026"), cancellation.Token);

        Assert.Equal(included.Id, Assert.Single(Assert.IsType<CostCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value)).EventId);
        Assert.Equal([1, 2], fixture.Events.SearchCalls.Select(call => call.Criteria.Page));
        Assert.All(fixture.Events.SearchCalls, call =>
        {
            Assert.Equal(2026, call.Criteria.Year);
            Assert.Equal(100, call.Criteria.PageSize);
            Assert.Equal(cancellation.Token, call.CancellationToken);
        });
        Assert.Empty(fixture.Proposals.EventCalls);
        Assert.Empty(fixture.Feedback.SummaryCalls);
    }

    [Theory]
    [InlineData("0001-01-01", "1")]
    [InlineData("9999-12-31", "9999")]
    public async Task GetCostCalendar_AcceptsYearBoundaries(string date, string year)
    {
        using var fixture = new Fixture();
        fixture.Events.Values.Add(CreateEvent(1, "Boundary", date, date, "speaker") with
        {
            Costs = new Dictionary<string, decimal> { ["Travel"] = 0m }
        });

        var result = await fixture.Function.GetCostCalendar(Request("speaker", year), default);

        Assert.Single(Assert.IsType<CostCalendarItemDto[]>(Assert.IsType<OkObjectResult>(result).Value));
    }

    [Fact]
    public async Task GetCostCalendar_SortsByDateThenCaseInsensitiveNameThenIdentifier()
    {
        using var fixture = new Fixture();
        fixture.Events.ReversePageItems = true;
        var first = CreateEvent(1, "alpha", "2026-01-01", "2026-01-01", "speaker");
        var second = CreateEvent(2, "ALPHA", "2026-01-01", "2026-01-01", "speaker");
        var third = CreateEvent(3, "Bravo", "2026-01-01", "2026-01-01", "speaker");
        var last = CreateEvent(4, "Aardvark", "2026-02-01", "2026-02-01", "speaker");
        fixture.Events.Values.AddRange(new[] { last, third, second, first }.Select(value => value with
        {
            Costs = new Dictionary<string, decimal> { ["Travel"] = 1m }
        }));

        var result = await fixture.Function.GetCostCalendar(Request("speaker", "2026"), default);

        Assert.Equal([first.Id, second.Id, third.Id, last.Id],
            Assert.IsType<CostCalendarItemDto[]>(Assert.IsType<OkObjectResult>(result).Value)
                .Select(item => item.EventId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetCostCalendar_PropagatesSecondPageErrorsAndCancellationWithoutPartialResults(bool cancel)
    {
        using var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        for (var index = 1; index <= 101; index++)
        {
            fixture.Events.Values.Add(CreateEvent(index, "Event", "2026-01-01", "2026-01-01", "speaker") with
            {
                Costs = new Dictionary<string, decimal> { ["Travel"] = 1m }
            });
        }

        Exception failure = cancel
            ? new OperationCanceledException(cancellation.Token)
            : new InvalidOperationException("Event search failed.");
        fixture.Events.SearchFailure = failure;
        fixture.Events.FailurePage = 2;

        var actual = await Record.ExceptionAsync(() =>
            fixture.Function.GetCostCalendar(Request("speaker", "2026"), cancellation.Token));

        Assert.Same(failure, actual);
        Assert.Equal([1, 2], fixture.Events.SearchCalls.Select(call => call.Criteria.Page));
        Assert.All(fixture.Events.SearchCalls, call => Assert.Equal(cancellation.Token, call.CancellationToken));
        Assert.Empty(fixture.Proposals.EventCalls);
        Assert.Empty(fixture.Feedback.SummaryCalls);
    }

    [Fact]
    public async Task GetFeedbackCalendar_RejectsMissingUserBeforeSearching()
    {
        using var fixture = new Fixture();

        var result = await fixture.Function.GetFeedbackCalendar(Request(year: "2026"), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(fixture.Events.SearchCalls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("10000")]
    public async Task GetFeedbackCalendar_RejectsInvalidYearBeforeSearching(string year)
    {
        using var fixture = new Fixture();

        var result = await fixture.Function.GetFeedbackCalendar(Request(year: year), default);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(fixture.Events.SearchCalls);
    }

    [Fact]
    public async Task GetFeedbackCalendar_ReturnsOnlyCurrentSpeakerProposalsWithFeedback()
    {
        using var fixture = new Fixture();
        var eventValue = CreateEvent(1, "Speaker event", "2026-03-10", "2026-03-11", "speaker");
        var ownProposal = CreateProposal(1, eventValue.Id, "speaker", "Own session", ProposalStatus.Cancelled);
        var anotherSpeakerProposal = CreateProposal(2, eventValue.Id, "other-speaker", "Private session");
        fixture.Events.Values.Add(eventValue);
        fixture.Proposals.Values.AddRange([ownProposal, anotherSpeakerProposal]);
        fixture.Feedback.Summaries[ownProposal.Id] = Summary(3, 2, 8.5, 9.5);
        fixture.Feedback.Summaries[anotherSpeakerProposal.Id] = Summary(7, 6, 7, 8);

        var result = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        var item = Assert.Single(Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value));
        Assert.Equal(new FeedbackCalendarItemDto(
            eventValue.Id,
            ownProposal.Id,
            "Speaker event",
            "Own session",
            new DateOnly(2026, 3, 10),
            new DateOnly(2026, 3, 11),
            3,
            2,
            8.5,
            9.5), item);
        Assert.Equal([ownProposal.Id], fixture.Feedback.SummaryCalls.Select(call => call.SessionId));
        Assert.Equal("speaker", Assert.Single(fixture.Events.SearchCalls).UserId);
    }

    [Fact]
    public async Task GetFeedbackCalendar_ContinuesPaginationAfterFirstPageIsFiltered()
    {
        using var fixture = new Fixture();
        for (var index = 0; index < 100; index++)
        {
            fixture.Events.Values.Add(CreateEvent(
                index + 1,
                $"Prior-year event {index:D3}",
                "2025-12-31",
                "2026-01-02",
                "speaker"));
        }

        var currentYearEvent = CreateEvent(101, "Current-year event", "2026-01-02", "2026-01-03", "speaker");
        fixture.Events.Values.Add(currentYearEvent);
        var proposal = CreateProposal(101, currentYearEvent.Id, "speaker", "Current-year session");
        fixture.Proposals.Values.Add(proposal);
        fixture.Feedback.Summaries[proposal.Id] = Summary(1, 0, 7, 8);

        var result = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        var item = Assert.Single(Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value));
        Assert.Equal(currentYearEvent.Id, item.EventId);
        Assert.Equal([1, 2], fixture.Events.SearchCalls.Select(call => call.Criteria.Page));
        Assert.All(fixture.Events.SearchCalls, call =>
        {
            Assert.Equal(2026, call.Criteria.Year);
            Assert.Equal(100, call.Criteria.PageSize);
        });
        Assert.Equal([currentYearEvent.Id], fixture.Proposals.EventCalls);
    }

    [Fact]
    public async Task GetFeedbackCalendar_UsesStartYearWhileGetCalendarKeepsOverlappingEvents()
    {
        using var fixture = new Fixture();
        var priorStart = CreateEvent(1, "Prior start", "2025-12-31", "2026-01-02", "speaker");
        var currentStart = CreateEvent(2, "Current start", "2026-12-31", "2027-01-02", "speaker");
        fixture.Events.Values.AddRange([priorStart, currentStart]);
        var priorProposal = CreateProposal(1, priorStart.Id, "speaker", "Prior session");
        var currentProposal = CreateProposal(2, currentStart.Id, "speaker", "Current session");
        fixture.Proposals.Values.AddRange([priorProposal, currentProposal]);
        fixture.Feedback.Summaries[priorProposal.Id] = Summary(1, 0, 6, 7);
        fixture.Feedback.Summaries[currentProposal.Id] = Summary(1, 0, 8, 9);

        var calendarResult = await fixture.Function.GetCalendar(
            Request(userId: "speaker", year: "2026"), default);
        var feedbackResult = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        Assert.Contains(
            Assert.IsType<List<CalendarEventDto>>(Assert.IsType<OkObjectResult>(calendarResult).Value),
            item => item.EventId == priorStart.Id);
        var feedbackItem = Assert.Single(Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(feedbackResult).Value));
        Assert.Equal(currentStart.Id, feedbackItem.EventId);
    }

    [Fact]
    public async Task GetFeedbackCalendar_ReturnsEachProposalWithFeedbackAndDoesNotRequireSettings()
    {
        using var fixture = new Fixture();
        var eventValue = CreateEvent(1, "Imported event", "2026-04-04", "2026-04-05", "speaker");
        var imported = CreateProposal(1, eventValue.Id, "speaker", "Imported session");
        var reviewed = CreateProposal(2, eventValue.Id, "speaker", "Reviewed session", ProposalStatus.Cancelled);
        var noFeedback = CreateProposal(3, eventValue.Id, "speaker", "Empty session");
        fixture.Events.Values.Add(eventValue);
        fixture.Proposals.Values.AddRange([imported, reviewed, noFeedback]);
        fixture.Feedback.Summaries[imported.Id] = Summary(2, 1, 7.5, 9.5);
        fixture.Feedback.Summaries[reviewed.Id] = Summary(1, 0, 10, 6);
        fixture.Feedback.Summaries[noFeedback.Id] = null;

        var result = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        var items = Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(
        [
            new FeedbackCalendarItemDto(
                eventValue.Id, imported.Id, "Imported event", "Imported session",
                new DateOnly(2026, 4, 4), new DateOnly(2026, 4, 5), 2, 1, 7.5, 9.5),
            new FeedbackCalendarItemDto(
                eventValue.Id, reviewed.Id, "Imported event", "Reviewed session",
                new DateOnly(2026, 4, 4), new DateOnly(2026, 4, 5), 1, 0, 10, 6)
        ], items);
        Assert.Equal([imported.Id, reviewed.Id, noFeedback.Id],
            fixture.Feedback.SummaryCalls.Select(call => call.SessionId));
        Assert.Equal(0, fixture.Feedback.SettingsReads);
    }

    [Fact]
    public async Task GetFeedbackCalendar_ReturnsAnEmptyArrayWhenNoProposalHasFeedback()
    {
        using var fixture = new Fixture();
        var eventValue = CreateEvent(1, "Event", "2026-04-04", "2026-04-05", "speaker");
        var proposal = CreateProposal(1, eventValue.Id, "speaker", "Empty session");
        fixture.Events.Values.Add(eventValue);
        fixture.Proposals.Values.Add(proposal);
        fixture.Feedback.Summaries[proposal.Id] = null;

        var result = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        Assert.Empty(Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value));
    }

    [Fact]
    public async Task GetFeedbackCalendar_SortsByDateThenEventNameSessionTitleAndIdentifiers()
    {
        using var fixture = new Fixture();
        var firstEvent = CreateEvent(1, "Alpha", "2026-01-01", "2026-01-02", "speaker");
        var secondEvent = CreateEvent(2, "Alpha", "2026-01-01", "2026-01-02", "speaker");
        var lastEvent = CreateEvent(3, "Bravo", "2026-01-01", "2026-01-02", "speaker");
        var laterEvent = CreateEvent(4, "Aardvark", "2026-02-01", "2026-02-02", "speaker");
        fixture.Events.Values.AddRange([firstEvent, secondEvent, lastEvent, laterEvent]);
        var proposals = new[]
        {
            CreateProposal(3, firstEvent.Id, "speaker", "Same title"),
            CreateProposal(2, firstEvent.Id, "speaker", "Same title"),
            CreateProposal(4, firstEvent.Id, "speaker", "Beta title"),
            CreateProposal(1, secondEvent.Id, "speaker", "Same title"),
            CreateProposal(5, lastEvent.Id, "speaker", "Alpha title"),
            CreateProposal(6, laterEvent.Id, "speaker", "First by date")
        };
        fixture.Proposals.Values.AddRange(proposals);
        foreach (var proposal in proposals)
        {
            fixture.Feedback.Summaries[proposal.Id] = Summary(1, 0, 1, 2);
        }

        var result = await fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), default);

        var items = Assert.IsType<FeedbackCalendarItemDto[]>(
            Assert.IsType<OkObjectResult>(result).Value);
        Assert.Equal(
        [
            (firstEvent.Id, proposals[2].Id),
            (firstEvent.Id, proposals[1].Id),
            (firstEvent.Id, proposals[0].Id),
            (secondEvent.Id, proposals[3].Id),
            (lastEvent.Id, proposals[4].Id),
            (laterEvent.Id, proposals[5].Id)
        ], items.Select(item => (item.EventId, item.ProposalId)));
    }

    [Fact]
    public async Task GetFeedbackCalendar_PropagatesCancellationTokenAndDoesNotReturnPartialResultsOnFailure()
    {
        using var fixture = new Fixture();
        var eventValue = CreateEvent(1, "Event", "2026-05-01", "2026-05-02", "speaker");
        var first = CreateProposal(1, eventValue.Id, "speaker", "First");
        var second = CreateProposal(2, eventValue.Id, "speaker", "Second");
        fixture.Events.Values.Add(eventValue);
        fixture.Proposals.Values.AddRange([first, second]);
        fixture.Feedback.Summaries[first.Id] = Summary(1, 0, 1, 2);
        fixture.Feedback.FailFor = second.Id;
        using var cancellation = new CancellationTokenSource();

        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Function.GetFeedbackCalendar(
            Request(userId: "speaker", year: "2026"), cancellation.Token));

        Assert.Equal(cancellation.Token, Assert.Single(fixture.Events.SearchCalls).CancellationToken);
        Assert.Equal(cancellation.Token, Assert.Single(fixture.Proposals.CancellationTokens));
        Assert.All(fixture.Feedback.SummaryCalls, call => Assert.Equal(cancellation.Token, call.CancellationToken));
    }

    private static HttpRequest Request(string? userId = null, string? year = null)
    {
        var query = new List<string>();
        if (userId is not null)
        {
            query.Add($"userId={Uri.EscapeDataString(userId)}");
        }

        if (year is not null)
        {
            query.Add($"year={Uri.EscapeDataString(year)}");
        }

        var request = new DefaultHttpContext().Request;
        request.QueryString = new QueryString(query.Count == 0 ? string.Empty : $"?{string.Join("&", query)}");
        return request;
    }

    private static Event CreateEvent(int id, string name, string startDate, string endDate, string ownerId) =>
        new()
        {
            Id = Guid.Parse($"00000000-0000-0000-0000-{id:D12}"),
            OwnerId = ownerId,
            Name = name,
            Location = "Online",
            StartDate = DateOnly.Parse(startDate),
            EndDate = DateOnly.Parse(endDate)
        };

    private static SessionProposal CreateProposal(
        int id,
        Guid eventId,
        string ownerId,
        string title,
        ProposalStatus status = ProposalStatus.Submitted) =>
        new()
        {
            Id = Guid.Parse($"10000000-0000-0000-0000-{id:D12}"),
            EventId = eventId,
            OwnerId = ownerId,
            Title = title,
            Status = status
        };

    private static SessionFeedbackSummary Summary(
        int feedbackCount,
        int commentCount,
        double averageSessionRating,
        double averageSpeakerRating) =>
        new()
        {
            FeedbackCount = feedbackCount,
            CommentCount = commentCount,
            AverageSessionRating = averageSessionRating,
            AverageSpeakerRating = averageSpeakerRating
        };

    private sealed class Fixture : IDisposable
    {
        public RequestCurrentUserContext CurrentUser { get; } = new();
        public StubEventService Events { get; }
        public StubProposalService Proposals { get; } = new();
        public StubFeedbackService Feedback { get; } = new();
        public CalendarFunction Function { get; }

        public Fixture()
        {
            this.Events = new StubEventService(this.CurrentUser);
            this.Function = new CalendarFunction(
                this.Events, this.Proposals, this.Feedback, this.CurrentUser);
        }

        public void Dispose()
        {
        }
    }

    private sealed class StubEventService(RequestCurrentUserContext currentUser) : IEventService
    {
        public List<Event> Values { get; } = [];
        public List<(string UserId, EventSearchCriteria Criteria, CancellationToken CancellationToken)> SearchCalls { get; } = [];
        public bool ReversePageItems { get; set; }
        public Exception? SearchFailure { get; set; }
        public int FailurePage { get; set; }

        public Task<PagedResult<Event>> SearchAsync(
            EventSearchCriteria criteria,
            CancellationToken cancellationToken = default)
        {
            var userId = currentUser.UserId;
            this.SearchCalls.Add((userId, criteria, cancellationToken));
            if (criteria.Page == this.FailurePage && this.SearchFailure is not null)
            {
                return Task.FromException<PagedResult<Event>>(this.SearchFailure);
            }

            var matchingEvents = this.Values
                .Where(value => value.OwnerId == userId)
                .Where(value => criteria.Year is not int year ||
                                value.StartDate <= new DateOnly(year, 12, 31) &&
                                value.EndDate >= new DateOnly(year, 1, 1))
                .OrderBy(value => value.StartDate)
                .ThenBy(value => value.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(value => value.Id)
                .ToArray();
            var pageSize = Math.Clamp(criteria.PageSize, 1, 100);
            var pageItems = matchingEvents.Skip((criteria.Page - 1) * pageSize).Take(pageSize).ToArray();
            if (this.ReversePageItems)
            {
                Array.Reverse(pageItems);
            }

            return Task.FromResult(new PagedResult<Event>(pageItems, criteria.Page, pageSize, matchingEvents.Length));
        }

        public Task<Event?> GetAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Event> CreateAsync(Event value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Event?> UpdateAsync(Event value, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(Guid eventId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubProposalService : ISessionProposalService
    {
        public List<SessionProposal> Values { get; } = [];
        public List<Guid> EventCalls { get; } = [];
        public List<CancellationToken> CancellationTokens { get; } = [];

        public Task<IReadOnlyList<SessionProposal>> ListByEventAsync(
            Guid eventId,
            CancellationToken cancellationToken = default)
        {
            this.EventCalls.Add(eventId);
            this.CancellationTokens.Add(cancellationToken);
            return Task.FromResult<IReadOnlyList<SessionProposal>>(
                this.Values.Where(proposal => proposal.EventId == eventId).ToArray());
        }

        public Task<SessionProposal?> GetAsync(
            Guid eventId,
            Guid proposalId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SessionProposal> CreateAsync(
            SessionProposal proposal,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SessionProposal?> UpdateAsync(
            SessionProposal proposal,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SessionProposal?> ChangeStatusAsync(
            Guid eventId,
            Guid proposalId,
            ProposalStatus status,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SessionProposal?> CancelAsync(
            Guid eventId,
            Guid proposalId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> DeleteAsync(
            Guid eventId,
            Guid proposalId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubFeedbackService : IFeedbackService
    {
        public Dictionary<Guid, SessionFeedbackSummary?> Summaries { get; } = [];
        public List<(Guid SessionId, CancellationToken CancellationToken)> SummaryCalls { get; } = [];
        public Guid? FailFor { get; set; }
        public int SettingsReads { get; private set; }

        public Task<SessionFeedbackSummary?> GetSummaryAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default)
        {
            this.SummaryCalls.Add((sessionId, cancellationToken));
            if (sessionId == this.FailFor)
            {
                return Task.FromException<SessionFeedbackSummary?>(
                    new InvalidOperationException("Feedback summary read failed."));
            }

            return Task.FromResult(this.Summaries.GetValueOrDefault(sessionId));
        }

        public Task<FeedbackSettings?> GetSettingsAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default)
        {
            this.SettingsReads++;
            throw new NotSupportedException();
        }

        public Task<(string? EventTitle, string? SessionTitle)> GetSessionTitlesAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<FeedbackSettings> SaveSettingsAsync(
            FeedbackSettings settings,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<SessionFeedback>> ListBySessionAsync(
            Guid sessionId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SessionFeedback> CreateAsync(
            Guid sessionId,
            SessionFeedbackSubmission submission,
            SessionFeedbackMetadata metadata,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task ImportSessionAsync(
            Guid sessionId,
            FeedbackSettings? settings,
            IReadOnlyList<SessionFeedbackImport> feedback,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
