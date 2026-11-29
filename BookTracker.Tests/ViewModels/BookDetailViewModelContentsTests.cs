using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace BookTracker.Tests.ViewModels;

// The Contents surface of the detail VM, against a substituted dispatcher. The
// handler's persistence is covered by AddContentsToBookHandlerTests.
[Trait("Category", TestCategories.Unit)]
public class BookDetailViewModelContentsTests
{
    private const int BookId = 7;
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private static BookDetail Detail(params WorkDetail[] works) => new(
        BookId, "Anthology", BookCategory.Fiction, BookStatus.Unread, 0, null, null, new DateTime(2026, 1, 1),
        Works: works, Editions: [], Tags: [], Series: null);

    private static WorkDetail WorkOf(string title, string author) => new(1, title, null, author, 1, "", []);

    private async Task<BookDetailViewModel> LoadedVmAsync(params WorkDetail[] works)
    {
        _dispatcher.Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>()).Returns(Detail(works));
        var vm = new BookDetailViewModel(
            new CoverPhotoUploader(Substitute.For<IBookCoverStorage>(), NullLogger<CoverPhotoUploader>.Instance),
            _dispatcher, TimeProvider.System);
        await vm.InitializeAsync(BookId);
        return vm;
    }

    [Fact]
    public async Task AddContentsAsync_sendsTheCommand_andReloads()
    {
        var vm = await LoadedVmAsync();
        _dispatcher.Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>())
            .Returns(new ContentsSaveResult(2, 1));
        _dispatcher.ClearReceivedCalls();
        var lines = new[] { new ContentsLine("A", null), new ContentsLine("B", "Bee") };

        var result = await vm.AddContentsAsync(lines, "Default");

        Assert.Equal(new ContentsSaveResult(2, 1), result);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddContentsToBook>(c => c!.BookId == BookId && c.Lines == lines && c.DefaultAuthor == "Default"),
            Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddContentsAsync_domainRefusal_setsError_andDoesNotReload()
    {
        var vm = await LoadedVmAsync();
        _dispatcher.Send(Arg.Any<AddContentsToBook>(), Arg.Any<CancellationToken>())
            .Returns<ContentsSaveResult>(_ => throw new DomainRuleException("Paste or type at least one line."));
        _dispatcher.ClearReceivedCalls();

        var result = await vm.AddContentsAsync([], null);

        Assert.Null(result);
        Assert.Equal("Paste or type at least one line.", vm.Error);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetBookDetail>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WorkTitles_listTheWorksOnTheBook()
    {
        var vm = await LoadedVmAsync(WorkOf("The Mist", "Stephen King"), WorkOf("Apt Pupil", "Stephen King"));

        Assert.Equal(["The Mist", "Apt Pupil"], vm.WorkTitles);
    }

    [Theory]
    [InlineData("Stephen King", "Stephen King")]
    [InlineData("Preston & Child", "")]
    [InlineData("Preston, Child, Pendergast", "")]
    public async Task SuggestedContentsAuthor_isTheFirstWorksSoleAuthor(string authorName, string expected)
    {
        var vm = await LoadedVmAsync(WorkOf("The Mist", authorName));

        Assert.Equal(expected, vm.SuggestedContentsAuthor);
    }

    [Fact]
    public async Task SuggestedContentsAuthor_isEmptyWhenTheBookHasNoWorks()
    {
        var vm = await LoadedVmAsync();

        Assert.Equal("", vm.SuggestedContentsAuthor);
    }
}
