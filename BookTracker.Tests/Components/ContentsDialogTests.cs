using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web.Components.Shared;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using NSubstitute;

namespace BookTracker.Tests.Components;

[Trait("Category", TestCategories.Component)]
public class ContentsDialogTests : ComponentTestBase
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private IRenderedComponent<MudDialogProvider> _dialogs = default!;
    private Task<IDialogReference>? _shown;

    public ContentsDialogTests()
    {
        Services.AddSingleton(_dispatcher);
        Services.AddSingleton(Substitute.For<IBookCoverStorage>());
    }

    private async Task OpenAsync()
    {
        var detail = new BookDetail(
            7, "Anthology", BookCategory.Fiction, BookStatus.Unread, 0, null, null, new DateTime(2026, 1, 1),
            Works: [new WorkDetail(1, "The Mist", null, "Stephen King", 1, "", [])],
            Editions: [], Tags: [], Series: null);
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(detail);
        _dispatcher.Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>())
            .Returns(new ContentsSaveResult(2, 1));

        var vm = new BookDetailViewModel(
            new CoverPhotoUploader(Services.GetRequiredService<IBookCoverStorage>(), NullLogger<CoverPhotoUploader>.Instance),
            _dispatcher, TimeProvider.System);
        await vm.InitializeAsync(7);

        Render<MudPopoverProvider>();
        _dialogs = Render<MudDialogProvider>();
        var dialogService = Services.GetRequiredService<IDialogService>();
        var parameters = new DialogParameters<ContentsDialog> { { x => x.VM, vm } };
        _shown = _dialogs.InvokeAsync(() => dialogService.ShowAsync<ContentsDialog>("Contents", parameters));
        await _shown;
    }

    private void Paste(string text)
    {
        var box = _dialogs.FindAll("textarea").Single();
        box.Change(text);
        _dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Read lines").Click();
    }

    private IReadOnlyList<string> TitleValues() =>
        _dialogs.FindAll(".contents-row input")
            .Select(i => i.GetAttribute("value") ?? "")
            .ToList();

    [Fact]
    public async Task DefaultAuthor_isPrefilledFromTheBook()
    {
        await OpenAsync();

        Assert.Contains(_dialogs.FindAll("input"), i => i.GetAttribute("value") == "Stephen King");
    }

    [Fact]
    public async Task ReadLines_showsRows_andMarksATitleAlreadyOnTheBook()
    {
        await OpenAsync();

        Paste("The Mist\nApt Pupil / Someone\nThe Body");

        Assert.Equal(3, _dialogs.FindAll(".contents-row").Count);
        Assert.Single(_dialogs.FindAll(".mud-chip"), c => c.TextContent.Trim() == "already on this book");
        Assert.Contains(_dialogs.FindAll("button"), b => b.TextContent.Trim() == "Save 2 work(s)");
    }

    [Fact]
    public async Task Save_isDisabled_whenThereAreNoNewRows()
    {
        await OpenAsync();

        Paste("The Mist");

        var save = _dialogs.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Save"));
        Assert.True(save.HasAttribute("disabled"));
    }

    [Fact]
    public async Task RemovingARow_dropsItFromTheCount()
    {
        await OpenAsync();
        Paste("Apt Pupil\nThe Body");

        _dialogs.FindAll("button[aria-label='Remove line']")[0].Click();

        Assert.Single(_dialogs.FindAll(".contents-row"));
        Assert.Contains(_dialogs.FindAll("button"), b => b.TextContent.Trim() == "Save 1 work(s)");
    }

    [Fact]
    public async Task Save_sendsTheEditedRows_andClosesWithASnackbar()
    {
        await OpenAsync();
        Paste("Apt Pupil\nThe Body / Someone");
        _dialogs.FindAll(".contents-row input")[0].Input("Apt Pupil (novella)");

        _dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Save 2 work(s)").Click();

        await _dispatcher.Received(1).Send(
            Arg.Is<AddContentsToBook>(c =>
                c!.BookId == 7
                && c.DefaultAuthor == "Stephen King"
                && c.Lines.SequenceEqual(new[]
                {
                    new ContentsLine("Apt Pupil (novella)", null),
                    new ContentsLine("The Body", "Someone"),
                })),
            Arg.Any<CancellationToken>());
        var result = await (await _shown!).Result;
        Assert.False(result!.Canceled);
    }

    [Fact]
    public async Task Cancel_closesWithoutSending()
    {
        await OpenAsync();

        _dialogs.FindAll("button").Single(b => b.TextContent.Trim() == "Cancel").Click();

        var result = await (await _shown!).Result;
        Assert.True(result!.Canceled);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>());
    }
}
