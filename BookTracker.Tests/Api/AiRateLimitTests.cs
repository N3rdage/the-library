using System.Net;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.TestHost;

namespace BookTracker.Tests.Api;

// The AI window behind the same TestServer as OnlineRateLimitTests. The POSTs
// here carry no X-Requested-With, so the /api group's filter answers 403 and no
// provider is called; the limiter runs before the filter and counts them all
// the same.
[Trait("Category", TestCategories.Unit)]
public class AiRateLimitTests
{
    private static readonly string[] AiCallingRoutes =
    [
        "/api/ai/advice",
        "/api/ai/shopping-suggestions",
        "/api/ai/genre-cleanup/1/suggestion",
        "/api/ai/collection-suggestions",
    ];

    [Fact]
    public async Task TheFourAiCallingRoutes_shareOneWindow_andRejectBeyondItWith429()
    {
        await using var app = await OnlineRateLimitTests.StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < AiEndpoints.PermitLimit; i++)
        {
            var allowed = await client.PostAsync(AiCallingRoutes[i % AiCallingRoutes.Length], null);
            Assert.Equal(HttpStatusCode.Forbidden, allowed.StatusCode);
        }

        foreach (var route in AiCallingRoutes)
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync(route, null)).StatusCode);
    }

    [Fact]
    public async Task AFullAiWindow_leavesTheOnlineLookupsAndTheOtherAiRoutesAlone()
    {
        await using var app = await OnlineRateLimitTests.StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < AiEndpoints.PermitLimit; i++)
            await client.PostAsync("/api/ai/advice", null);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/online/isbn/123")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/ai/genre-cleanup/1/genres", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/ai/shopping-suggestions/wishlist", null)).StatusCode);
    }

    [Fact]
    public async Task AFullOnlineWindow_leavesTheAiRoutesAlone()
    {
        await using var app = await OnlineRateLimitTests.StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < OnlineEndpoints.PermitLimit; i++)
            await client.GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/ai/advice", null)).StatusCode);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task ARefusedRequest_takesNoPermitFromTheAiWindow(string site)
    {
        await using var app = await OnlineRateLimitTests.StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < AiEndpoints.PermitLimit + 5; i++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/advice");
            request.Headers.Add("Sec-Fetch-Site", site);
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/ai/advice", null)).StatusCode);
    }
}
