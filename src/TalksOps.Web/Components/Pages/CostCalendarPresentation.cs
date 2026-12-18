using System.Globalization;
using TalksOps.ApiClient.Contracts;

namespace TalksOps.Web.Components.Pages;

/// <summary>One category shared by the annual legend, chart, and event details.</summary>
public sealed record CostCalendarCategory(string Name, string Color);

/// <summary>A cost amount and its currency-free, English representation.</summary>
public sealed record CostCalendarAmount(decimal Value)
{
    /// <summary>Rounds the amount to two decimal places for display.</summary>
    public string Display => decimal.Round(this.Value, 2, MidpointRounding.AwayFromZero)
        .ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>A category amount used as both a chart bar and a detail row.</summary>
public sealed record CostCalendarCost(CostCalendarCategory Category, CostCalendarAmount Amount);

/// <summary>Presentation data for one event; the total is not a category.</summary>
public sealed record CostCalendarEvent(
    Guid EventId,
    string EventName,
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<CostCalendarCost> Costs,
    CostCalendarAmount Total);

/// <summary>Events whose start dates fall in the specified month.</summary>
public sealed record CostCalendarMonth(int Month, IReadOnlyList<CostCalendarEvent> Events);

/// <summary>Annual data shared by the chart, legend, and monthly cards.</summary>
public sealed class CostCalendarPresentation
{
    private static readonly string[] CategoryColors =
    [
        "#0072B2", "#E69F00", "#009E73", "#CC79A7",
        "#D55E00", "#56B4E9", "#6F4E9C", "#8B5A2B",
        "#B33A5B", "#537A38", "#427D87", "#B25922"
    ];

    private CostCalendarPresentation(
        IReadOnlyList<CostCalendarCategory> categories,
        IReadOnlyList<CostCalendarEvent> events,
        IReadOnlyList<CostCalendarMonth> months,
        IReadOnlyList<CostCalendarCost> summaryCosts,
        CostCalendarAmount summaryTotal)
    {
        this.Categories = categories;
        this.Events = events;
        this.Months = months;
        this.SummaryCosts = summaryCosts;
        this.SummaryTotal = summaryTotal;
    }

    /// <summary>Categories for the annual legend, in deterministic order.</summary>
    public IReadOnlyList<CostCalendarCategory> Categories { get; }

    /// <summary>Events for the chart, in the order supplied by the API.</summary>
    public IReadOnlyList<CostCalendarEvent> Events { get; }

    /// <summary>All twelve months, containing the same event objects as the chart.</summary>
    public IReadOnlyList<CostCalendarMonth> Months { get; }

    /// <summary>Annual category totals and the absolute annual total.</summary>
    public IReadOnlyList<CostCalendarCost> SummaryCosts { get; }

    /// <summary>The sum of all event totals for the year.</summary>
    public CostCalendarAmount SummaryTotal { get; }

    /// <summary>Projects the API response without changing its values or event order.</summary>
    public static CostCalendarPresentation Create(IReadOnlyList<CostCalendarItemDto> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        // Pick a recorded spelling independently of dictionary and event enumeration order.
        var names = items.SelectMany(item => item.Costs.Keys)
            .Select(name => name.Trim())
            .OrderBy(name => name, StringComparer.Ordinal)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var categoryMap = new Dictionary<string, CostCalendarCategory>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < names.Length; index++)
        {
            categoryMap.Add(names[index], new CostCalendarCategory(
                names[index], CategoryColors[index % CategoryColors.Length]));
        }

        var events = items.Select(item =>
        {
            var amounts = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            foreach (var cost in item.Costs)
            {
                var name = cost.Key.Trim();
                amounts.TryGetValue(name, out var existing);
                amounts[name] = existing + cost.Value;
            }

            var costs = amounts
                .Select(amount => new CostCalendarCost(categoryMap[amount.Key], new CostCalendarAmount(amount.Value)))
                .OrderBy(cost => cost.Category.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new CostCalendarEvent(item.EventId, item.EventName, item.StartDate, item.EndDate,
                costs, new CostCalendarAmount(item.TotalCosts));
        }).ToArray();

        var months = Enumerable.Range(1, 12)
            .Select(month => new CostCalendarMonth(month, events.Where(item => item.StartDate.Month == month).ToArray()))
            .ToArray();
        var summaryCosts = categoryMap.Values
            .Select(category => new CostCalendarCost(category, new CostCalendarAmount(events
                .SelectMany(item => item.Costs)
                .Where(cost => ReferenceEquals(cost.Category, category))
                .Sum(cost => cost.Amount.Value))))
            .ToArray();
        var summaryTotal = new CostCalendarAmount(events.Sum(item => item.Total.Value));
        return new CostCalendarPresentation(categoryMap.Values.ToArray(), events, months, summaryCosts, summaryTotal);
    }
}
