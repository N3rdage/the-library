using System.Collections.Concurrent;
using System.Diagnostics;
using BookTracker.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace BookTracker.Tests.Telemetry;

// A real request through the app's own tracing setup: what a processor
// registered after it sees is what the exporter would be handed.
[Trait("Category", TestCategories.Unit)]
public class QueryRedactionPipelineTests
{
    private sealed class CaptureProcessor : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Ended { get; } = new();

        public override void OnEnd(Activity data) => Ended.Enqueue(data);
    }

    [Fact]
    public async Task RequestActivity_NeverCarriesTheBorrowerName()
    {
        var capture = new CaptureProcessor();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
            "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/";
        builder.Services.AddHttpContextAccessor();
        Assert.True(ProgramSetup.AddApplicationInsights(builder));
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(capture));

        await using var app = builder.Build();
        app.MapGet("/api/loans/calendar.ics", () => Results.Ok());
        await app.StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/loans/calendar.ics?borrower=SecretName");
        response.EnsureSuccessStatusCode();

        Assert.True(SpinWait.SpinUntil(
            () => capture.Ended.Any(a => a.Kind == ActivityKind.Server), TimeSpan.FromSeconds(10)));
        Assert.All(capture.Ended, a =>
            Assert.DoesNotContain(a.TagObjects, t => t.Value?.ToString()?.Contains("SecretName") == true));
        var request = capture.Ended.First(a => a.Kind == ActivityKind.Server);
        Assert.Equal("?borrower=Redacted", request.GetTagItem("url.query"));
    }
}
