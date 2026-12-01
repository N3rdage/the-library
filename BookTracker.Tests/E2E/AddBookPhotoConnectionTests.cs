using Microsoft.Playwright;
using SkiaSharp;

namespace BookTracker.Tests.E2E;

/// <summary>
/// The app with an AI provider and cover storage configured (fake values; nothing is called),
/// so /books/add shows both photo pickers.
/// </summary>
public class PhotoPickersFixture : PlaywrightFixture, IAsyncLifetime
{
    private static readonly string[] Variables = ["AI__Anthropic__ApiKey", "CoverStorage__ConnectionString"];

    public PhotoPickersFixture()
    {
        Environment.SetEnvironmentVariable("AI__Anthropic__ApiKey", "test-key-not-real");
        Environment.SetEnvironmentVariable("CoverStorage__ConnectionString", "UseDevelopmentStorage=true");
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        foreach (var name in Variables) Environment.SetEnvironmentVariable(name, null);
    }
}

/// <summary>
/// Backlog #663: on /books/add with nothing touched, choosing a photo on the phone ended in
/// "Reconnecting to server" and the photo was not used; typing an ISBN or switching on "No ISBN"
/// first made it work. This drives the same sequence in a real browser against the real circuit
/// and asserts the connection survives and the server handles the file, in each page state.
/// </summary>
[Trait("Category", TestCategories.E2E)]
public class AddBookPhotoConnectionTests : IClassFixture<PhotoPickersFixture>, IAsyncLifetime
{
    private readonly PhotoPickersFixture _fixture;
    private IBrowserContext? _context;
    private IPage? _page;
    private readonly List<string> _closedSockets = [];
    private readonly List<string> _consoleErrors = [];
    private readonly TaskCompletionSource _socketOpened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public AddBookPhotoConnectionTests(PhotoPickersFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        _context = await _fixture.Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = _fixture.BaseUrl,
            IgnoreHTTPSErrors = true,
        });
        _page = await _context.NewPageAsync();
        _page.WebSocket += (_, socket) =>
        {
            _socketOpened.TrySetResult();
            socket.Close += (_, _) => _closedSockets.Add(socket.Url);
        };
        _page.Console += (_, message) =>
        {
            if (message.Type == "error") _consoleErrors.Add(message.Text);
        };
    }

    public async Task DisposeAsync()
    {
        if (_context is not null) await _context.DisposeAsync();
    }

    public enum PageState { Untouched, IsbnTyped, NoIsbnOn }

    [Theory]
    [InlineData(PageState.Untouched)]
    [InlineData(PageState.IsbnTyped)]
    [InlineData(PageState.NoIsbnOn)]
    public async Task ChoosingAPhoto_keepsTheCircuitConnected_andTheServerHandlesTheFile(PageState state)
    {
        var page = _page!;
        await page.GotoAsync("/books/add");

        // The circuit is the page's websocket to the server; wait for it, then for the page to settle.
        await _socketOpened.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Assertions.Expect(page.GetByText("Take or choose photos")).ToBeVisibleAsync();

        if (state == PageState.IsbnTyped)
        {
            var isbn = page.GetByLabel("Look up by ISBN");
            await isbn.FillAsync("9780345391803");
            await isbn.BlurAsync();
        }
        else if (state == PageState.NoIsbnOn)
        {
            await page.GetByLabel("No ISBN (pre-1974 book)").CheckAsync();
            await Assertions.Expect(page.GetByText("Search by title and/or author")).ToBeVisibleAsync();
        }

        var jpeg = MakeJpeg();

        // Fill from a photo: the multiple-file input. The server reads the resized photo and shows a thumbnail.
        await page.Locator("input[type=file][multiple]").SetInputFilesAsync(new FilePayload
        {
            Name = "photo.jpg",
            MimeType = "image/jpeg",
            Buffer = jpeg,
        });
        await Assertions.Expect(page.Locator("img[alt='Photo 1']")).ToBeVisibleAsync();
        AssertConnected(page);

        // Cover photo: the single-file input. The server starts the crop step.
        await page.Locator("input[type=file]:not([multiple])").SetInputFilesAsync(new FilePayload
        {
            Name = "cover.jpg",
            MimeType = "image/jpeg",
            Buffer = jpeg,
        });
        await Assertions.Expect(page.GetByText("Drag the box to move it and the corner to resize it.")).ToBeVisibleAsync();
        AssertConnected(page);
    }

    private void AssertConnected(IPage page)
    {
        Assert.Empty(_closedSockets);
        Assert.Empty(_consoleErrors);
        // Blazor's default reconnect dialog, shown while the circuit is down.
        var reconnect = page.Locator("#components-reconnect-modal");
        Assert.False(reconnect.IsVisibleAsync().GetAwaiter().GetResult(), "The reconnect dialog is showing.");
    }

    private static byte[] MakeJpeg()
    {
        using var bitmap = new SKBitmap(200, 300);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SteelBlue);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }
}
