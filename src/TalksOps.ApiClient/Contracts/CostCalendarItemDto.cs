namespace TalksOps.ApiClient.Contracts;

/// <summary>Annual cost summary for an event, with the original cost names and amounts.</summary>
public sealed record CostCalendarItemDto(
    Guid EventId,
    string EventName,
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyDictionary<string, decimal> Costs,
    decimal TotalCosts);
