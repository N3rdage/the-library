using System.Reflection;
using BookTracker.Web.Components.Shared;
using BookTracker.Web.Services.Covers;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using NSubstitute;

namespace BookTracker.Tests.Components;

/// <summary>
/// The picker attaches its browser side in <c>OnAfterRenderAsync</c> and releases it on disposal.
/// A prerendered instance is disposed without ever reaching <c>OnAfterRenderAsync</c>, and calling
/// JavaScript then throws, so disposal releases only what was attached (backlog #667).
/// </summary>
[Trait("Category", TestCategories.Component)]
public class CoverPhotoPickerDisposalTests : ComponentTestBase
{
    private static CoverPhotoUploader EnabledUploader()
    {
        var storage = Substitute.For<IBookCoverStorage>();
        storage.IsEnabled.Returns(true);
        return new CoverPhotoUploader(storage, NullLogger<CoverPhotoUploader>.Instance);
    }

    [Fact]
    public async Task Disposal_beforeTheFirstRenderCompletes_makesNoJavaScriptCall()
    {
        // As at prerender: the component exists and is disposed, but OnAfterRenderAsync never runs.
        var js = Substitute.For<IJSRuntime>();
        var picker = new CoverPhotoPicker();
        Inject(picker, "Uploader", EnabledUploader());
        Inject(picker, "JS", js);
        Inject(picker, "Logger", NullLogger<CoverPhotoPicker>.Instance);

        await picker.DisposeAsync();

        Assert.Empty(js.ReceivedCalls());
    }

    [Fact]
    public async Task Disposal_afterAttaching_releasesTheBrowserSide()
    {
        Services.AddSingleton(EnabledUploader());
        var picker = Render<CoverPhotoPicker>();
        JSInterop.VerifyInvoke("CoverPhotoCrop.attach");

        await picker.Instance.DisposeAsync();

        JSInterop.VerifyInvoke("CoverPhotoCrop.release");
    }

    private static void Inject(CoverPhotoPicker picker, string name, object value)
    {
        var property = typeof(CoverPhotoPicker).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"CoverPhotoPicker has no injected property '{name}'.");
        property.SetValue(picker, value);
    }
}
