using BookTracker.Application;
using BookTracker.Application.Series;
using BookTracker.Web.Components.Pages.Books;
using BookTracker.Web.Components.Shared;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BookTracker.Tests.Components;

/// <summary>
/// Backlog #663: on /books/add, choosing a photo on an untouched page returned to "Reconnecting
/// to server". Both pickers sit inside the page's EditForm with a DataAnnotationsValidator, so
/// the theory under test is that choosing a file notifies the EditContext, requests validation,
/// submits the form or throws.
/// </summary>
[Trait("Category", TestCategories.Component)]
public class AddPagePhotoTests : ComponentTestBase
{
    public enum Picker { FillFromPhoto, CoverPhoto }
    public enum PageState { Untouched, IsbnTyped, NoIsbnOn }

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public AddPagePhotoTests()
    {
        _dispatcher.Query(Arg.Any<GetSeriesOptions>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<SeriesPickerOption>());
        _dispatcher.Query(Arg.Any<GetSeriesMatchCandidates>(), Arg.Any<CancellationToken>())
            .Returns(new SeriesMatchCandidates(null, [], 0));

        var storage = Substitute.For<IBookCoverStorage>();
        storage.IsEnabled.Returns(true);
        var options = new AIOptions { Anthropic = { ApiKey = "test-key" } };

        Services.AddSingleton(_dispatcher);
        Services.AddSingleton(Substitute.For<IBookLookupService>());
        Services.AddSingleton(new CoverPhotoUploader(storage, NullLogger<CoverPhotoUploader>.Instance));
        Services.AddSingleton(Options.Create(options));
        Services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        Services.AddSingleton(NullLogger<BookAddViewModel>.Instance);
        Services.AddSingleton(NullLogger<CoverPhotoPicker>.Instance);
        Services.AddSingleton<SeriesMatchService>();
        Services.AddSingleton<AIProviderFactory>();
        Services.AddSingleton<BookPhotoMatcher>();
        Services.AddSingleton(NullLogger<BookPhotoMatcher>.Instance);
        Services.AddTransient<BookAddViewModel>();
        Services.AddTransient<BookFormViewModel>();
        Services.AddTransient<EditionFormViewModel>();
        Services.AddTransient<CopyFormViewModel>();
        Services.AddTransient<MudGenrePickerViewModel>();
        Services.AddLogging();
    }

    [Theory]
    [InlineData(Picker.FillFromPhoto, PageState.Untouched)]
    [InlineData(Picker.FillFromPhoto, PageState.IsbnTyped)]
    [InlineData(Picker.FillFromPhoto, PageState.NoIsbnOn)]
    [InlineData(Picker.CoverPhoto, PageState.Untouched)]
    [InlineData(Picker.CoverPhoto, PageState.IsbnTyped)]
    [InlineData(Picker.CoverPhoto, PageState.NoIsbnOn)]
    public void ChoosingAFile_neitherValidatesNorSubmits(Picker picker, PageState state)
    {
        Render<MudBlazor.MudPopoverProvider>();
        var cut = Render<Add>();

        if (state == PageState.IsbnTyped)
        {
            cut.Find("[data-isbn-lookup-input] input").Change("9780345391803");
        }
        else if (state == PageState.NoIsbnOn)
        {
            cut.Find("input[type=checkbox]").Change(true);
        }

        var editContext = cut.FindComponent<EditForm>().Instance.EditContext!;
        var fieldChanged = 0;
        var validationRequested = 0;
        editContext.OnFieldChanged += (_, _) => fieldChanged++;
        editContext.OnValidationRequested += (_, _) => validationRequested++;
        var sendsBefore = SendCount();

        var coverInput = cut.FindComponent<CoverPhotoPicker>().FindComponent<InputFile>();
        var input = picker == Picker.CoverPhoto
            ? coverInput
            : cut.FindComponents<InputFile>().Single(i => !ReferenceEquals(i.Instance, coverInput.Instance));

        input.UploadFiles(InputFileContent.CreateFromBinary([0xFF, 0xD8, 0xFF, 0xD9], "photo.jpg", contentType: "image/jpeg"));

        Assert.Equal(0, fieldChanged);
        Assert.Equal(0, validationRequested);
        Assert.Equal(sendsBefore, SendCount());
        Assert.Empty(cut.FindAll(".validation-message"));

        // The handler ran. bUnit's file is not a framework IBrowserFile, so the photo read refuses it.
        if (picker == Picker.CoverPhoto)
        {
            cut.WaitForAssertion(() => Assert.Contains("Drag the box to move it", cut.Markup));
            JSInterop.VerifyInvoke("CoverPhotoCrop.open");
        }
        else
        {
            cut.WaitForAssertion(() => Assert.Contains("That file isn't an image this browser can read.", cut.Markup));
        }
    }

    private int SendCount() => _dispatcher.ReceivedCalls().Count(c => c.GetMethodInfo().Name == "Send");
}
