using System.Text.Json;
using BookTracker.Application;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The committed bookcase-ui/src/api/openapi.json must be the document the /api
// group serves, because the Vue front end generates its types from it.
[Trait("Category", TestCategories.Unit)]
public class ApiDocumentTests
{
    private const string RefreshEnvironmentVariable = "UPDATE_OPENAPI";

    [Fact]
    public async Task CommittedDocument_matchesTheApiGroup()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<IDispatcher>());
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(Substitute.For<IMarkdownDocumentService>());
        builder.Services.AddApiDocument();
        var app = builder.Build();
        app.MapApi();
        app.MapApiDocument();
        await app.StartAsync();

        var served = await app.GetTestClient().GetStringAsync(ApiDocument.Path);
        await app.StopAsync();

        var current = Normalise(served);
        var path = Path.Combine(RepoRoot(), "bookcase-ui", "src", "api", "openapi.json");

        if (Environment.GetEnvironmentVariable(RefreshEnvironmentVariable) == "1")
        {
            await File.WriteAllTextAsync(path, current);
            return;
        }

        var committed = Normalise(await File.ReadAllTextAsync(path));
        Assert.True(committed == current,
            "bookcase-ui/src/api/openapi.json is out of date. Refresh it with "
            + $"dotnet test BookTracker.Tests -e {RefreshEnvironmentVariable}=1 --filter FullyQualifiedName~ApiDocumentTests "
            + "then npm --prefix bookcase-ui run api:types.");
    }

    private static string Normalise(string json) =>
        JsonSerializer.Serialize(
            JsonSerializer.Deserialize<JsonElement>(json),
            new JsonSerializerOptions { WriteIndented = true, NewLine = "\n" }) + "\n";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BookTracker.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("BookTracker.slnx not found above the test binaries.");
    }
}
