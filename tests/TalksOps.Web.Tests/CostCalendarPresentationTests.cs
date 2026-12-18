using System.Globalization;
using TalksOps.ApiClient.Contracts;
using TalksOps.Web.Components.Pages;

namespace TalksOps.Web.Tests;

public sealed class CostCalendarPresentationTests
{
    [Fact]
    public void Create_SharesAggregatedCategoriesAndAmountsBetweenChartAndMonths()
    {
        var first = CreateEvent(1, new DateOnly(2026, 1, 3), new DateOnly(2026, 2, 1),
            new Dictionary<string, decimal>
            {
                ["Hotel"] = 10.10m,
                ["hotel"] = 2.34m,
                [" hOTEL "] = 0.005m,
                ["Total"] = 3.005m,
                ["Zero"] = 0m
            }, 15.45m);
        var second = CreateEvent(2, new DateOnly(2026, 1, 3), new DateOnly(2026, 1, 3),
            new Dictionary<string, decimal> { [" hotel "] = 1.2345m, ["Total"] = 0m }, 1.2345m);
        var third = CreateEvent(3, new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 2),
            new Dictionary<string, decimal> { ["HOTEL"] = 0m }, 0m);

        var presentation = CostCalendarPresentation.Create([first, second, third]);

        Assert.Equal(3, presentation.Categories.Count);
        Assert.Equal(12, presentation.Months.Count);
        Assert.Equal(new[] { first.EventId, second.EventId, third.EventId },
            presentation.Events.Select(item => item.EventId));
        Assert.Equal(new[] { first.EventId, second.EventId },
            presentation.Months[0].Events.Select(item => item.EventId));
        Assert.Empty(presentation.Months[1].Events);
        Assert.Same(presentation.Events[2], Assert.Single(presentation.Months[11].Events));

        var hotel = Assert.Single(presentation.Categories, category =>
            string.Equals(category.Name, "hotel", StringComparison.OrdinalIgnoreCase));
        var totalCategory = Assert.Single(presentation.Categories, category => category.Name == "Total");
        Assert.NotSame(hotel, totalCategory);
        Assert.Equal(12.445m + 1.2345m, Assert.Single(presentation.SummaryCosts,
            cost => cost.Category == hotel).Amount.Value);
        Assert.Equal(3.005m, Assert.Single(presentation.SummaryCosts,
            cost => cost.Category == totalCategory).Amount.Value);
        Assert.Equal(15.45m + 1.2345m, presentation.SummaryTotal.Value);

        foreach (var chartEvent in presentation.Events)
        {
            var cardEvent = Assert.Single(presentation.Months[chartEvent.StartDate.Month - 1].Events,
                item => item.EventId == chartEvent.EventId);
            Assert.Same(chartEvent, cardEvent);
            Assert.Equal(chartEvent.Costs.Count, chartEvent.Costs.Select(cost => cost.Category.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.Equal(chartEvent.Total.Value, chartEvent.Costs.Sum(cost => cost.Amount.Value));
            foreach (var bar in chartEvent.Costs)
            {
                var row = Assert.Single(cardEvent.Costs, cost => ReferenceEquals(cost.Category, bar.Category));
                Assert.Same(bar, row);
                Assert.Same(bar.Category, Assert.Single(presentation.Categories,
                    category => ReferenceEquals(category, bar.Category)));
                Assert.Equal(bar.Category.Color, row.Category.Color);
                Assert.False(string.Equals("#000000", bar.Category.Color, StringComparison.OrdinalIgnoreCase));
            }
        }

        Assert.Same(hotel, Assert.Single(presentation.Events[0].Costs, cost => cost.Category == hotel).Category);
        Assert.Equal(12.445m, Assert.Single(presentation.Events[0].Costs, cost => cost.Category == hotel).Amount.Value);
        Assert.Equal(0m, Assert.Single(presentation.Events[0].Costs, cost => cost.Category.Name == "Zero").Amount.Value);
        Assert.Equal(3.005m, Assert.Single(presentation.Events[0].Costs, cost => cost.Category == totalCategory).Amount.Value);
        Assert.Equal(15.45m, presentation.Events[0].Total.Value);
        Assert.Same(hotel, Assert.Single(presentation.Events[1].Costs, cost => cost.Category == hotel).Category);
        Assert.Same(hotel, Assert.Single(presentation.Events[2].Costs).Category);
        Assert.Equal(5, first.Costs.Count);
        Assert.Equal(0.005m, first.Costs[" hOTEL "]);
    }

    [Fact]
    public void Create_UsesDeterministicRecordedSpellingAndColorsRegardlessOfInputOrder()
    {
        var first = CreateEvent(1, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1),
            new Dictionary<string, decimal> { ["Hotel"] = 1m, [" hOTEL "] = 2m }, 3m);
        var second = CreateEvent(2, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 1),
            new Dictionary<string, decimal> { ["hotel"] = 0m, ["Travel"] = 3m }, 3m);

        var forward = CostCalendarPresentation.Create([first, second]);
        var reverse = CostCalendarPresentation.Create([second, first]);

        Assert.Equal(forward.Categories, reverse.Categories);
        var hotel = Assert.Single(forward.Categories, category =>
            string.Equals(category.Name, "hotel", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(hotel.Name, new[] { "Hotel", "hOTEL", "hotel" });
    }

    [Fact]
    public void Create_FormatsAmountsInEnglishAndKeepsTotalSeparate()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");
            var item = CreateEvent(1, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1),
                new Dictionary<string, decimal> { ["Total"] = 0.0000000000000000000000000001m, ["Zero"] = 0m },
                1234.56789m);

            var projected = Assert.Single(CostCalendarPresentation.Create([item]).Events);

            Assert.Equal("0.00", Assert.Single(projected.Costs,
                cost => cost.Category.Name == "Total").Amount.Display);
            Assert.Equal("0.00", Assert.Single(projected.Costs, cost => cost.Category.Name == "Zero").Amount.Display);
            Assert.Equal("1234.57", projected.Total.Display);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Theory]
    [InlineData("52.1", "52.10")]
    [InlineData("34", "34.00")]
    [InlineData("10.105", "10.11")]
    [InlineData("3.004", "3.00")]
    [InlineData("-3.005", "-3.01")]
    public void CostCalendarAmount_AlwaysDisplaysTwoDecimalPlaces(string value, string expected)
    {
        var amount = new CostCalendarAmount(decimal.Parse(value, CultureInfo.InvariantCulture));

        Assert.Equal(expected, amount.Display);
    }

    [Fact]
    public void Create_ManyCategoriesKeepTheirNamesAndNeverUseBlack()
    {
        var costs = Enumerable.Range(0, 40).ToDictionary(index => $"Category {index}", _ => 0m);
        var item = CreateEvent(1, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1), costs, 0m);

        var presentation = CostCalendarPresentation.Create([item]);

        Assert.Equal(costs.Count, presentation.Categories.Count);
        Assert.Equal(costs.Count, Assert.Single(presentation.Events).Costs.Count);
        Assert.All(presentation.Categories, category =>
        {
            Assert.Contains(category.Name, costs.Keys);
            Assert.False(string.Equals("#000000", category.Color, StringComparison.OrdinalIgnoreCase));
        });
    }

    private static CostCalendarItemDto CreateEvent(
        int id, DateOnly start, DateOnly end, IReadOnlyDictionary<string, decimal> costs, decimal total) =>
        new(new Guid(id, 0, 0, new byte[8]), $"Event {id}", start, end, costs, total);
}
