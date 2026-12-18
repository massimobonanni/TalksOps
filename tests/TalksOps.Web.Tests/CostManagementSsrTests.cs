using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TalksOps.ApiClient;
using TalksOps.ApiClient.Contracts;
using TalksOps.Core.Contracts;
using TalksOps.Web.Components;

namespace TalksOps.Web.Tests;

public sealed class CostManagementSsrTests
{
    [Fact]
    public async Task AuthenticatedPrerender_LoadsCostCalendarOnceAndRendersIt()
    {
        var title = "Private cost event";
        using var handler = new CostCalendarHandler(title);
        await using var factory = new WebApplicationFactory<App>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authentication:UseFakeAccount", "true");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<ITalksOpsApiClient>(new TalksOpsApiClient(
                    new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") },
                    new TestUser()));
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var signInResponse = await client.GetAsync("/auth/dev-login?returnUrl=%2Fcost-management");
        Assert.Equal(HttpStatusCode.Redirect, signInResponse.StatusCode);
        using var response = await client.GetAsync("/cost-management");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(title, html);
        Assert.Contains("Total", html);
        Assert.Contains("12.50", html);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal("/api/calendar/costs", handler.Path);
    }

    private sealed class TestUser : ICurrentUserContext
    {
        public string UserId => "ssr-test-user";
    }

    private sealed class CostCalendarHandler(string title) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.RequestCount++;
            this.Method = request.Method;
            this.Path = request.RequestUri!.AbsolutePath;
            var year = DateTime.Today.Year;
            var item = new CostCalendarItemDto(
                Guid.NewGuid(),
                title,
                new DateOnly(year, 1, 5),
                new DateOnly(year, 1, 5),
                new Dictionary<string, decimal> { ["Hotel"] = 12.5m },
                12.5m);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[] { item })
            });
        }
    }
}
