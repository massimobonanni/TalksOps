using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TalksOps.Vote.Tests;

public sealed class VoteHostTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/auth/login")]
    [InlineData("/events")]
    [InlineData("/feedback")]
    [InlineData("/Feedback.cshtml")]
    [InlineData("/not-a-guid")]
    [InlineData("/5ca91a95-85c1-4667-8354-2e5e25c4c750/extra")]
    public async Task UnimplementedRoutes_ReturnNotFoundWithoutRedirect(string path)
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task ApiClient_UsesConfiguredBaseAddressWithoutFunctionKey()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["TalksOpsApi:BaseAddress"] = "https://api.example.test/",
                    ["TalksOpsApi:FunctionKey"] = "not-used"
                })));

        using var client = factory.Services.GetRequiredService<IHttpClientFactory>().CreateClient("TalksOpsApi");

        Assert.Equal(new Uri("https://api.example.test/"), client.BaseAddress);
        Assert.False(client.DefaultRequestHeaders.Contains("x-functions-key"));
    }
}
