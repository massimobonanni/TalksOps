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

public sealed class PublicFeedbackSsrTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyFeedback_ReturnsUnavailableWithoutRedirectOrApiCalls(bool signedIn)
    {
        using var handler = new FeedbackCalendarHandler();
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        if (signedIn)
        {
            using var signIn = await client.GetAsync("/auth/dev-login");
            Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        }

        using var response = await client.GetAsync($"/feedback/{Guid.NewGuid()}");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("Feedback is not available.", body);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task FeedbackCalendar_RequiresAuthentication()
    {
        using var handler = new FeedbackCalendarHandler();
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync("/feedback");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location!.AbsolutePath);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData("/events")]
    [InlineData("/cost-management")]
    public async Task SpeakerRoutes_RequireAuthentication(string path)
    {
        using var handler = new FeedbackCalendarHandler();
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/login", response.Headers.Location!.AbsolutePath);
        Assert.DoesNotContain("Private feedback session", body);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task InteractiveServerInitializer_IsAvailableWithoutSigningIn()
    {
        using var handler = new FeedbackCalendarHandler();
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync("/_blazor/initializers");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task FeedbackCalendar_AuthenticatedPrerenderLoadsPrivateData()
    {
        using var handler = new FeedbackCalendarHandler();
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var signIn = await client.GetAsync("/auth/dev-login?returnUrl=%2Ffeedback");
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);

        using var response = await client.GetAsync("/feedback");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Private feedback session", html);
        Assert.Contains("Private feedback event", html);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("/api/calendar/feedback", handler.Path);
    }

    private static HttpClient CreateClient(WebApplicationFactory<App> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    private static WebApplicationFactory<App> CreateFactory(FeedbackCalendarHandler handler) =>
        new WebApplicationFactory<App>().WithWebHostBuilder(builder =>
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

    private sealed class TestUser : ICurrentUserContext
    {
        public string UserId => "ssr-test-user";
    }

    private sealed class FeedbackCalendarHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public string? Path { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.RequestCount++;
            this.Path = request.RequestUri!.AbsolutePath;
            var year = DateTime.Today.Year;
            var item = new FeedbackCalendarItemDto(
                Guid.NewGuid(), Guid.NewGuid(), "Private feedback event", "Private feedback session",
                new DateOnly(year, 1, 5), new DateOnly(year, 1, 5), 1, 0, 8, 9);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[] { item })
            });
        }
    }
}
