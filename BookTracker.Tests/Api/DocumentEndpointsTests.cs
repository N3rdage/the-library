using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The documents endpoint behind a TestServer, with the markdown service substituted.
// The rendering and link filtering are covered by the service's own tests.
[Trait("Category", TestCategories.Unit)]
public class DocumentEndpointsTests
{
    private readonly IMarkdownDocumentService _documents = Substitute.For<IMarkdownDocumentService>();

    private async Task<HttpResponseMessage> GetAsync(string path)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<IDispatcher>());
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(_documents);

        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return await app.GetTestClient().GetAsync(path);
    }

    [Fact]
    public async Task Get_aKnownName_returnsTitleHtmlAndHeadings()
    {
        _documents.Get("user-guide").Returns(new MarkdownDocument("user-guide", "<h2 id=\"intro\">Intro</h2>",
            [new MarkdownHeading("Intro", "intro")]));

        var response = await GetAsync("/api/documents/user-guide");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("User manual", json.GetProperty("title").GetString());
        Assert.Equal("<h2 id=\"intro\">Intro</h2>", json.GetProperty("html").GetString());
        var heading = json.GetProperty("headings")[0];
        Assert.Equal("Intro", heading.GetProperty("text").GetString());
        Assert.Equal("intro", heading.GetProperty("id").GetString());
    }

    [Fact]
    public async Task Get_theStyleGuide_isTitledStyleGuide()
    {
        _documents.Get("style-guide").Returns(new MarkdownDocument("style-guide", "<p>x</p>", []));

        var json = await (await GetAsync("/api/documents/style-guide")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Style guide", json.GetProperty("title").GetString());
        Assert.Equal(0, json.GetProperty("headings").GetArrayLength());
    }

    [Fact]
    public async Task Get_anUnknownName_isA404Problem()
    {
        _documents.Get("nope").Returns((MarkdownDocument?)null);

        var response = await GetAsync("/api/documents/nope");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
