using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;

namespace TalksOps.Functions;

/// <summary>Provides annual calendar data for the current user.</summary>
public sealed class CalendarFunction(
    IEventService events,
    ISessionProposalService proposals,
    IFeedbackService feedback,
    RequestCurrentUserContext currentUser)
{
    private readonly IEventService events = events ?? throw new ArgumentNullException(nameof(events));
    private readonly ISessionProposalService proposals = proposals ?? throw new ArgumentNullException(nameof(proposals));
    private readonly IFeedbackService feedback = feedback ?? throw new ArgumentNullException(nameof(feedback));
    private readonly RequestCurrentUserContext currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));

    /// <summary>Returns events and their proposal statuses for a calendar year.</summary>
    [Function(nameof(GetCalendar))]
    public async Task<IActionResult> GetCalendar(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "calendar")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = this.ValidateRequest(request, out var year);
        if (validationError is not null)
        {
            return validationError;
        }

        var allEvents = await this.LoadEventsForYearAsync(year, cancellationToken);
        var calendar = new List<CalendarEventDto>(allEvents.Count);
        foreach (var value in allEvents)
        {
            var eventProposals = await this.proposals.ListByEventAsync(value.Id, cancellationToken);
            calendar.Add(new CalendarEventDto(
                value.Id,
                value.Name,
                value.StartDate,
                value.EndDate,
                eventProposals.Select(proposal => proposal.Status.ToString()).ToArray(),
                value.OfficialWebsiteUrl,
                value.CallForPapersUrl,
                value.CallForPapersDeadline));
        }

        return new OkObjectResult(calendar);
    }

    /// <summary>Returns feedback summaries for the current user's sessions starting in a calendar year.</summary>
    [Function(nameof(GetFeedbackCalendar))]
    public async Task<IActionResult> GetFeedbackCalendar(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "calendar/feedback")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = this.ValidateRequest(request, out var year);
        if (validationError is not null)
        {
            return validationError;
        }

        var allEvents = await this.LoadEventsForYearAsync(year, cancellationToken);
        var items = new List<FeedbackCalendarItemDto>();
        foreach (var value in allEvents.Where(value => value.StartDate.Year == year))
        {
            var eventProposals = await this.proposals.ListByEventAsync(value.Id, cancellationToken);
            foreach (var proposal in eventProposals.Where(proposal =>
                         proposal.EventId == value.Id &&
                         string.Equals(proposal.OwnerId, this.currentUser.UserId, StringComparison.Ordinal)))
            {
                var summary = await this.feedback.GetSummaryAsync(proposal.Id, cancellationToken);
                if (summary is not null)
                {
                    items.Add(new FeedbackCalendarItemDto(
                        value.Id,
                        proposal.Id,
                        value.Name,
                        proposal.Title,
                        value.StartDate,
                        value.EndDate,
                        summary.FeedbackCount,
                        summary.CommentCount,
                        summary.AverageSessionRating,
                        summary.AverageSpeakerRating));
                }
            }
        }

        return new OkObjectResult(items
            .OrderBy(item => item.StartDate)
            .ThenBy(item => item.EventName, StringComparer.Ordinal)
            .ThenBy(item => item.SessionTitle, StringComparer.Ordinal)
            .ThenBy(item => item.EventId)
            .ThenBy(item => item.ProposalId)
            .ToArray());
    }

    /// <summary>Returns the current user's events with registered costs starting in a calendar year.</summary>
    [Function(nameof(GetCostCalendar))]
    public async Task<IActionResult> GetCostCalendar(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "calendar/costs")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = this.ValidateRequest(request, out var year);
        if (validationError is not null)
        {
            return validationError;
        }

        var allEvents = await this.LoadEventsForYearAsync(year, cancellationToken);
        return new OkObjectResult(allEvents
            .Where(value => value.StartDate.Year == year && value.Costs.Count > 0)
            .Select(value => new CostCalendarItemDto(
                value.Id,
                value.Name,
                value.StartDate,
                value.EndDate,
                value.Costs,
                value.TotalCosts))
            .OrderBy(item => item.StartDate)
            .ThenBy(item => item.EventName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.EventId)
            .ToArray());
    }

    /// <summary>Validates the current-user query value and calendar year used by the endpoints.</summary>
    private IActionResult? ValidateRequest(HttpRequest request, out int year)
    {
        if (!this.currentUser.TryInitialize(request.Query["userId"].ToString()))
        {
            year = default;
            return new BadRequestObjectResult("A user identifier is required.");
        }

        if (!int.TryParse(request.Query["year"], out year) || year is < 1 or > 9999)
        {
            return new BadRequestObjectResult("A valid calendar year is required.");
        }

        return null;
    }

    /// <summary>Collects all pages before the caller applies endpoint-specific event filters.</summary>
    private async Task<List<TalksOps.Core.Domain.Event>> LoadEventsForYearAsync(
        int year,
        CancellationToken cancellationToken)
    {
        var allEvents = new List<TalksOps.Core.Domain.Event>();
        var page = 1;
        int totalCount;
        do
        {
            var result = await this.events.SearchAsync(new EventSearchCriteria
            {
                Year = year,
                Page = page++,
                PageSize = 100
            }, cancellationToken);
            allEvents.AddRange(result.Items);
            totalCount = result.TotalCount;
        }
        while (allEvents.Count < totalCount);

        return allEvents;
    }
}
