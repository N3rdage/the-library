using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.ViewModels;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using NSubstitute;
using Xunit;
using BooksDetail = BookTracker.Web.Components.Pages.Books.Detail;

namespace BookTracker.Tests.Components;

// The synopsis on the book page: the book's own and each work's with its work
// (a single-work book shows the book's first, labelled when both show), the
// source as a caption, plain text only, and no box when there is nothing to show.
[Trait("Category", TestCategories.Component)]
public class BookDetailSynopsisTests : ComponentTestBase
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public BookDetailSynopsisTests()
    {
        Services.AddSingleton(_dispatcher);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(Substitute.For<IBookCoverStorage>());
        Services.AddSingleton<Microsoft.Extensions.Logging.ILogger<CoverPhotoUploader>>(NullLogger<CoverPhotoUploader>.Instance);
        Services.AddTransient<CoverPhotoUploader>();
        Services.AddTransient<LendDialogViewModel>();
        Services.AddTransient<RemoveCopyDialogViewModel>();
        Services.AddTransient<BookDetailViewModel>();
    }

    private static WorkDetail Work(int id, string title, SynopsisDetail? synopsis = null) =>
        new(id, title, null, "Stephen King", 1, "", [], synopsis);

    private IRenderedComponent<BooksDetail> RenderDetail(SynopsisDetail? bookSynopsis, params WorkDetail[] works)
    {
        var detail = new BookDetail(
            7, "Skeleton Crew", BookCategory.Fiction, BookStatus.Unread, 0, null, null, new DateTime(2026, 1, 1),
            Works: works, Editions: [], Tags: [], Series: null, Synopsis: bookSynopsis);
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(detail);
        Render<MudPopoverProvider>();
        Render<MudDialogProvider>();
        return Render<BooksDetail>(p => p.Add(x => x.BookId, 7));
    }

    private static IReadOnlyList<string> Synopses(IRenderedComponent<BooksDetail> cut) =>
        cut.FindAll("[data-testid=synopsis] .mud-typography-body2").Select(e => e.TextContent).ToList();

    [Fact]
    public void SingleWork_withoutItsOwn_showsTheWorksSynopsis_withItsSource()
    {
        var cut = RenderDetail(null, Work(1, "The Mist", new SynopsisDetail("Fog.", SynopsisSource.OpenLibrary)));

        Assert.Equal(["Fog."], Synopses(cut));
        Assert.Equal("From Open Library", cut.Find("[data-testid=synopsis-source]").TextContent);
        Assert.Empty(cut.FindAll("[data-testid=synopsis-label]"));
    }

    [Fact]
    public void SingleWork_withBoth_showsTheBooksLabelledFirst_thenTheWorks_eachWithItsSource()
    {
        var cut = RenderDetail(new SynopsisDetail("The book.", SynopsisSource.Manual),
            Work(1, "The Mist", new SynopsisDetail("The work.", SynopsisSource.Ai)));

        Assert.Equal(["The book.", "The work."], Synopses(cut));
        Assert.Equal(["Typed by you", "Written by AI"],
            cut.FindAll("[data-testid=synopsis-source]").Select(e => e.TextContent));
        var label = Assert.Single(cut.FindAll("[data-testid=synopsis-label]"));
        Assert.Equal("About this book", label.TextContent);
        Assert.Same(cut.FindAll("[data-testid=synopsis]")[0], label.Closest("[data-testid=synopsis]"));
    }

    [Fact]
    public void SingleWork_withOnlyItsOwn_showsTheBooksSynopsis_unlabelled()
    {
        var cut = RenderDetail(new SynopsisDetail("The book.", SynopsisSource.Manual), Work(1, "The Mist"));

        Assert.Equal(["The book."], Synopses(cut));
        Assert.Empty(cut.FindAll("[data-testid=synopsis-label]"));
    }

    [Fact]
    public void NoSynopsisAnywhere_rendersNoSynopsisBox()
    {
        var cut = RenderDetail(null, Work(1, "The Mist"));

        Assert.Empty(cut.FindAll("[data-testid=synopsis]"));
    }

    [Fact]
    public void MultiWork_withoutItsOwn_doesNotBorrowAWorksSynopsis()
    {
        var cut = RenderDetail(null,
            Work(1, "The Mist", new SynopsisDetail("Fog.", SynopsisSource.Trove)),
            Work(2, "The Raft"));

        Assert.Empty(cut.FindAll("[data-testid=synopsis]"));
    }

    [Fact]
    public void MultiWork_showsTheBooksSynopsis_andEachWorksWhenExpanded()
    {
        var cut = RenderDetail(new SynopsisDetail("Twenty stories.", SynopsisSource.GoogleBooks),
            Work(1, "The Mist", new SynopsisDetail("Fog.", SynopsisSource.Ai)),
            Work(2, "The Raft"));
        Assert.Equal(["Twenty stories."], Synopses(cut));

        cut.FindAll(".mud-list-item").First(li => li.TextContent.Contains("The Mist")).Click();

        Assert.Equal(["Twenty stories.", "Fog."], Synopses(cut));
        Assert.Equal(["From Google Books", "Written by AI"],
            cut.FindAll("[data-testid=synopsis-source]").Select(e => e.TextContent));
    }

    [Fact]
    public void Synopsis_isPlainText_withParagraphBreaksKept()
    {
        var cut = RenderDetail(new SynopsisDetail("<b>Bold</b>\n\nSecond.", SynopsisSource.Manual), Work(1, "The Mist"));

        var text = cut.Find("[data-testid=synopsis] .mud-typography-body2");
        Assert.Empty(text.QuerySelectorAll("b"));
        Assert.Equal("<b>Bold</b>\n\nSecond.", text.TextContent);
        Assert.Contains("white-space: pre-line", text.GetAttribute("style"));
    }
}
