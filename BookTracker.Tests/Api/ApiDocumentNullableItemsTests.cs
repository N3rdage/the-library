using System.Text.Json;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BookTracker.Tests.Api;

// A list whose element type is a nullable reference type must come out with nullable items.
[Trait("Category", TestCategories.Unit)]
public class ApiDocumentNullableItemsTests
{
    private sealed record Labels(IReadOnlyList<string?> Maybe, List<string?> MaybeList, List<string> Always);

    [Fact]
    public async Task ListItems_areNullableOnlyWhenTheElementTypeIs()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddApiDocument();
        var app = builder.Build();
        app.MapGet("/api/labels", () => new Labels([], [], []));
        app.MapApiDocument();
        await app.StartAsync();

        var served = await app.GetTestClient().GetStringAsync(ApiDocument.Path);
        await app.StopAsync();

        var properties = JsonDocument.Parse(served).RootElement
            .GetProperty("components").GetProperty("schemas").GetProperty("Labels").GetProperty("properties");
        Assert.Contains("null", ItemTypes(properties, "maybe"));
        Assert.Contains("null", ItemTypes(properties, "maybeList"));
        Assert.DoesNotContain("null", ItemTypes(properties, "always"));
    }

    private static string[] ItemTypes(JsonElement properties, string name)
    {
        var type = properties.GetProperty(name).GetProperty("items").GetProperty("type");
        return type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
    }
}
