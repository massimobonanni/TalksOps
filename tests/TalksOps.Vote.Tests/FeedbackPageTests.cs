using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using TalksOps.ApiClient.Contracts;

namespace TalksOps.Vote.Tests;

public sealed class FeedbackPageTests
{
    private static readonly Guid SessionId = Guid.Parse("5ca91a95-85c1-4667-8354-2e5e25c4c750");
    private static string Path => $"/{SessionId}";

    [Fact]
    public async Task AvailableFeedback_DisplaysTitlesFormAndNoStore()
    {
        var handler = new ApiHandler(Available());
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("Example event", body);
        Assert.Contains("Example session", body);
        Assert.Contains("<form", body);
        Assert.Contains("feedback.css", body);
        Assert.Equal(10, Regex.Matches(body, "type=\"radio\" name=\"Input.SessionRating\"").Count);
        Assert.Equal(10, Regex.Matches(body, "type=\"radio\" name=\"Input.SpeakerRating\"").Count);
        Assert.Contains("Choose a rating", body);
        Assert.Equal((HttpMethod.Get, PathForApi()), Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task FeedbackAssets_AreServed()
    {
        await using var factory = CreateFactory(new ApiHandler());
        using var client = CreateClient(factory);

        using var css = await client.GetAsync("/feedback.css");
        using var script = await client.GetAsync("/feedback.js");

        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Contains(".rating-option", await css.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnavailableFeedback_ReturnsNotFoundWithoutTitlesOrForm(bool notFound)
    {
        var apiResponse = notFound
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : JsonResponse(new PublicFeedbackDto("Secret event", "Secret session", false));
        var handler = new ApiHandler(apiResponse);
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("Feedback is not available.", body);
        Assert.DoesNotContain("Secret", body);
        Assert.DoesNotContain("<form", body);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task ValidSubmission_SendsContractAndConfirmsOnlyCreated()
    {
        var handler = new ApiHandler(Available(), new HttpResponseMessage(HttpStatusCode.Created));
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);

        using var response = await SubmitAsync(client, token, "1", "10", "Great session");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("Thank you!", body);
        Assert.Equal((HttpMethod.Post, PathForApi()), handler.Requests[1]);
        Assert.Equal(2, handler.Requests.Count);
        var submitted = JsonSerializer.Deserialize<SubmitFeedbackRequest>(
            handler.PostedBody!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(new SubmitFeedbackRequest(1, 10, "Great session"), submitted);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task SubmissionOtherThanCreated_NeverConfirms(HttpStatusCode apiStatus)
    {
        var handler = new ApiHandler(Available(), new HttpResponseMessage(apiStatus));
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);

        using var response = await SubmitAsync(client, token, "5", "6", "");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(apiStatus is HttpStatusCode.OK or HttpStatusCode.NoContent
            ? HttpStatusCode.BadGateway : apiStatus, response.StatusCode);
        Assert.DoesNotContain("Thank you!", body);
        Assert.Contains(apiStatus == HttpStatusCode.NotFound
            ? "Feedback is not available." : "feedback", body, StringComparison.OrdinalIgnoreCase);
        if (apiStatus == HttpStatusCode.NotFound)
        {
            Assert.DoesNotContain("Example event", body);
            Assert.DoesNotContain("Example session", body);
            Assert.DoesNotContain("<form", body);
        }

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("", "5")]
    [InlineData("0", "5")]
    [InlineData("5", "11")]
    [InlineData("5.5", "5")]
    [InlineData("5", "")]
    public async Task InvalidRatings_ShowValidationWithoutPosting(string session, string speaker)
    {
        var handler = new ApiHandler(Available(), Available());
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);

        using var response = await SubmitAsync(client, token, session, speaker, "");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("validation-summary-errors", body);
        Assert.Contains("<form", body);
        Assert.DoesNotContain("Thank you!", body);
        Assert.All(handler.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task CommentBeyondLimit_ShowsValidationWithoutPosting()
    {
        var handler = new ApiHandler(Available(), Available());
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);

        using var response = await SubmitAsync(client, token, "5", "5", new string('a', 4001));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Contains("The comment cannot exceed 4000 characters.", body);
        Assert.All(handler.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task InvalidSubmission_PreservesSelectedRatings()
    {
        var handler = new ApiHandler(Available(), Available());
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);

        using var response = await SubmitAsync(client, token, "3", "7", new string('a', 4001));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Matches("name=\"Input.SessionRating\" value=\"3\" checked=\"checked\"", body);
        Assert.Matches("name=\"Input.SpeakerRating\" value=\"7\" checked=\"checked\"", body);
        Assert.Contains("3/10", body);
        Assert.Contains("7/10", body);
        Assert.All(handler.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task CommentAtLimit_IsAccepted()
    {
        var handler = new ApiHandler(Available(), new HttpResponseMessage(HttpStatusCode.Created));
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        var token = await GetTokenAsync(client);
        var comment = new string('a', 4000);

        using var response = await SubmitAsync(client, token, "5", "5", comment);

        Assert.Contains("Thank you!", await response.Content.ReadAsStringAsync());
        var submitted = JsonSerializer.Deserialize<SubmitFeedbackRequest>(
            handler.PostedBody!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(comment, submitted?.Comment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RateLimit_IsVisibleAndPreservesRetryAfterWithoutRetry(bool submission)
    {
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.TryAddWithoutValidation("Retry-After", "30");
        var handler = submission ? new ApiHandler(Available(), limited) : new ApiHandler(limited);
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var response = submission
            ? await SubmitAsync(client, await GetTokenAsync(client), "5", "5", "")
            : await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("30", response.Headers.RetryAfter?.ToString());
        Assert.Contains("Too many requests", body);
        Assert.Contains("Retry-After: 30", body);
        Assert.DoesNotContain("Thank you!", body);
        Assert.Equal(submission ? 2 : 1, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task LoadError_IsVisibleWithoutForm(HttpStatusCode apiStatus)
    {
        var handler = new ApiHandler(new HttpResponseMessage(apiStatus));
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(apiStatus == HttpStatusCode.Redirect ? HttpStatusCode.BadGateway : apiStatus, response.StatusCode);
        Assert.Contains("Unable to load feedback", body);
        Assert.DoesNotContain("<form", body);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task InvalidBackendJson_ShowsErrorWithoutForm()
    {
        var handler = new ApiHandler(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{invalid", System.Text.Encoding.UTF8, "application/json")
        });
        await using var factory = CreateFactory(handler);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("Unable to load feedback", body);
        Assert.DoesNotContain("<form", body);
    }

    private static WebApplicationFactory<Program> CreateFactory(ApiHandler handler) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddHttpClient("TalksOpsApi").ConfigurePrimaryHttpMessageHandler(() => handler)));

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> GetTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Path);
        var body = await response.Content.ReadAsStringAsync();
        var match = Regex.Match(body, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> SubmitAsync(
        HttpClient client, string token, string session, string speaker, string comment) =>
        client.PostAsync(Path, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["Input.SessionRating"] = session,
            ["Input.SpeakerRating"] = speaker,
            ["Input.Comment"] = comment
        }));

    private static string PathForApi() => $"/api/feedback/{SessionId}";
    private static HttpResponseMessage Available() => JsonResponse(new PublicFeedbackDto("Example event", "Example session", true));
    private static HttpResponseMessage JsonResponse(PublicFeedbackDto feedback) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(feedback) };

    private sealed class ApiHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> responses = new(responses);
        public List<(HttpMethod Method, string Path)> Requests { get; } = [];
        public string? PostedBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add((request.Method, request.RequestUri!.AbsolutePath));
            if (request.Content is not null)
            {
                this.PostedBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return this.responses.Dequeue();
        }
    }
}
