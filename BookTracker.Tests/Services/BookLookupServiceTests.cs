using System.Net;
using System.Text;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;
using BookTracker.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BookTracker.Tests.Services;

[Trait("Category", TestCategories.Unit)]
public class BookLookupServiceTests
{
    private const string Isbn = "9780645840407";

    [Fact]
    public async Task LookupByIsbnAsync_UsesOpenLibraryFirst_AndDoesNotCallDownstreamProviders()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "title": "Open Library Title",
                    "authors": [ { "name": "OL Author" } ]
                  }
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Open Library", result!.Source);
        Assert.Equal("Open Library Title", result.Title);
        Assert.DoesNotContain(handler.Requests, r => r.Contains("googleapis.com"));
        Assert.DoesNotContain(handler.Requests, r => r.Contains("trove.nla.gov.au"));
    }

    [Fact]
    public async Task LookupByIsbnAsync_FallsThroughToTrove_WhenOpenLibraryAndGoogleBooksMiss()
    {
        var handler = new FakeHandler
        {
            // Open Library returns an empty object: no key matching the ISBN.
            ["openlibrary.org/api/books"] = OkJson("{}"),
            // Google Books returns no items.
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }"""),
            ["trove.nla.gov.au"] = OkJson($$"""
                {
                  "category": [
                    {
                      "code": "book",
                      "records": {
                        "total": 1,
                        "work": [
                          {
                            "title": "Trove Title",
                            "contributor": ["Trove Author"],
                            "issued": "2022",
                            "subject": ["Horror", "Fiction"]
                          }
                        ]
                      }
                    }
                  ]
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Trove", result!.Source);
        Assert.Equal("Trove Title", result.Title);
        Assert.Equal("Trove Author", result.Author);
        Assert.Equal(2022, result.DatePrinted?.Year);
        Assert.Contains(result.GenreCandidates, g => g.Contains("Horror", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LookupByIsbnAsync_SkipsTroveSilently_WhenApiKeyMissing()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }""")
        };

        var svc = CreateService(handler, troveKey: "");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Null(result);
        Assert.DoesNotContain(handler.Requests, r => r.Contains("trove.nla.gov.au"));
    }

    [Fact]
    public async Task LookupByIsbnAsync_HandlesSingleValueTroveFields_AsStringsOrArrays()
    {
        // Trove v3 sometimes returns multi-valued fields as a single string
        // instead of a one-element array when there's only one value. The
        // service should treat both shapes identically.
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }"""),
            ["trove.nla.gov.au"] = OkJson("""
                {
                  "category": [
                    {
                      "code": "book",
                      "records": {
                        "total": 1,
                        "work": [
                          {
                            "title": "Solo Title",
                            "contributor": "Solo Author",
                            "issued": "2019",
                            "subject": "Mystery"
                          }
                        ]
                      }
                    }
                  ]
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Solo Author", result!.Author);
        Assert.Contains(result.GenreCandidates, g => g.Contains("Mystery", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task LookupByIsbnAsync_ReturnsNull_WhenTroveReturnsNoWork()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }"""),
            ["trove.nla.gov.au"] = OkJson("""
                {
                  "category": [
                    { "code": "book", "records": { "total": 0 } }
                  ]
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task LookupByIsbnAsync_ReturnsNull_ForMalformedIsbn()
    {
        var handler = new FakeHandler();
        var svc = CreateService(handler, troveKey: "present");

        var result = await svc.LookupByIsbnAsync("not-an-isbn", CancellationToken.None);

        Assert.Null(result);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task LookupByIsbnAsync_PopulatesSeries_FromOpenLibraryDetailsView()
    {
        // Open Library's `jscmd=data` view (the curated abbreviated shape) does
        // NOT include the series field. Series lives only in `jscmd=details`.
        // The service makes two OL calls — data for the friendly fields, then
        // details for series — and combines the result. This test proves both
        // calls happen and the details payload is what populates Series.
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "title": "Sourcery",
                    "authors": [ { "name": "Terry Pratchett" } ]
                  }
                }
                """),
            ["jscmd=details"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "details": {
                      "series": [ "Discworld -- 5" ]
                    }
                  }
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Sourcery", result!.Title);
        Assert.Equal("Discworld", result.Series);
        Assert.Equal(5, result.SeriesNumber);
        Assert.Equal("5", result.SeriesNumberRaw);
        Assert.Contains(handler.Requests, r => r.Contains("jscmd=details"));
    }

    [Fact]
    public async Task LookupByIsbnAsync_LeavesSeriesNull_WhenDetailsCallFails()
    {
        // Graceful degrade: if the details call fails (404, parse error, etc.),
        // the data view still produces a valid result with Series=null. The
        // suggestion banner falls back to local title/author matching.
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "title": "Sourcery",
                    "authors": [ { "name": "Terry Pratchett" } ]
                  }
                }
                """)
            // No mock for jscmd=details — handler returns 404, service swallows.
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Sourcery", result!.Title);
        Assert.Null(result.Series);
        Assert.Null(result.SeriesNumber);
        Assert.Null(result.WorkKey);
    }

    [Fact]
    public async Task LookupByIsbnAsync_TakesTheWorkKey_FromTheFirstWorkInTheDetailsView()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": { "title": "Sourcery" }
                }
                """),
            ["jscmd=details"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "details": {
                      "works": [ { "key": "/works/OL45804W" }, { "key": "/works/OL99W" } ]
                    }
                  }
                }
                """)
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("/works/OL45804W", result!.WorkKey);
        Assert.Null(result.Series);
    }

    [Fact]
    public async Task LookupByIsbnAsync_IpLiteralOpenLibraryCovers_FallThroughToTheIsbnCover_AndKeepTheRestOfTheResult()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "title": "Sourcery",
                    "authors": [ { "name": "Terry Pratchett" } ],
                    "publishers": [ { "name": "Corgi" } ],
                    "cover": {
                      "large": "https://169.254.169.254/latest/meta-data/x.jpg",
                      "medium": "https://10.0.0.5/x-M.jpg"
                    }
                  }
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal($"https://covers.openlibrary.org/b/isbn/{Isbn}-L.jpg", result!.CoverUrl);
        Assert.Equal("Open Library", result.Source);
        Assert.Equal("Sourcery", result.Title);
        Assert.Equal("Terry Pratchett", result.Author);
        Assert.Equal("Corgi", result.Publisher);
    }

    [Fact]
    public async Task LookupByIsbnAsync_IpLiteralLargeCover_FallsThroughToTheMediumCover()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson($$"""
                {
                  "ISBN:{{Isbn}}": {
                    "title": "Sourcery",
                    "cover": {
                      "large": "https://169.254.169.254/latest/meta-data/x.jpg",
                      "medium": "https://covers.openlibrary.org/b/id/1-M.jpg"
                    }
                  }
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "present");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("https://covers.openlibrary.org/b/id/1-M.jpg", result?.CoverUrl);
    }

    [Fact]
    public void FirstAcceptableCoverUrl_EveryCandidateRefused_ReturnsNull()
    {
        var svc = CreateService(new FakeHandler(), troveKey: "");

        Assert.Null(svc.FirstAcceptableCoverUrl("Open Library", Isbn,
            "https://169.254.169.254/x.jpg", null, "http://covers.openlibrary.org/x.jpg", "  "));
    }

    [Fact]
    public void FirstAcceptableCoverUrl_ReturnsTheFirstAcceptableCandidateTrimmed()
    {
        var svc = CreateService(new FakeHandler(), troveKey: "");

        Assert.Equal("https://covers.openlibrary.org/b/id/2-M.jpg", svc.FirstAcceptableCoverUrl("Open Library", Isbn,
            "https://user:pw@covers.openlibrary.org/x.jpg", "  https://covers.openlibrary.org/b/id/2-M.jpg  ", "https://covers.openlibrary.org/b/id/3-M.jpg"));
    }

    private static string OpenLibraryData() => $$"""
        { "ISBN:{{Isbn}}": { "title": "The Hobbit", "authors": [ { "name": "J.R.R. Tolkien" } ] } }
        """;

    [Fact]
    public async Task LookupByIsbnAsync_OpenLibraryEditionDescriptionAsString_IsCleanedAndSourced()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson(OpenLibraryData()),
            ["jscmd=details"] = OkJson($$"""
                { "ISBN:{{Isbn}}": { "details": { "description": "<p>A hobbit &amp; a ring.</p>", "works": [ { "key": "/works/OL1W" } ] } } }
                """)
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("A hobbit & a ring.", result!.Description);
        Assert.Equal(SynopsisSource.OpenLibrary, result.DescriptionSource);
        Assert.DoesNotContain(handler.Requests, r => r.Contains("/works/OL1W.json"));
    }

    [Fact]
    public async Task LookupByIsbnAsync_OpenLibraryWorkDescriptionAsObject_IsFetchedWhenTheEditionHasNone()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson(OpenLibraryData()),
            ["jscmd=details"] = OkJson($$"""
                { "ISBN:{{Isbn}}": { "details": { "works": [ { "key": "/works/OL1W" } ] } } }
                """),
            ["/works/OL1W.json"] = OkJson("""
                { "description": { "type": "/type/text", "value": "There and back again." } }
                """)
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("There and back again.", result!.Description);
        Assert.Equal(SynopsisSource.OpenLibrary, result.DescriptionSource);
    }

    [Fact]
    public async Task LookupByIsbnAsync_OpenLibraryWorkDescriptionAsString_IsUsed()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson(OpenLibraryData()),
            ["jscmd=details"] = OkJson($$"""
                { "ISBN:{{Isbn}}": { "details": { "works": [ { "key": "/works/OL1W" } ] } } }
                """),
            ["/works/OL1W.json"] = OkJson("""{ "description": "Plain work text." }""")
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("Plain work text.", result!.Description);
    }

    [Fact]
    public async Task LookupByIsbnAsync_OpenLibraryWorkFetchFails_StillReturnsTheLookupWithoutADescription()
    {
        var handler = new FakeHandler
        {
            ["jscmd=data"] = OkJson(OpenLibraryData()),
            ["jscmd=details"] = OkJson($$"""
                { "ISBN:{{Isbn}}": { "details": { "works": [ { "key": "/works/OL1W" } ] } } }
                """),
            ["/works/OL1W.json"] = new HttpResponseMessage(HttpStatusCode.InternalServerError)
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("The Hobbit", result!.Title);
        Assert.Null(result.Description);
        Assert.Equal(SynopsisSource.None, result.DescriptionSource);
    }

    [Fact]
    public async Task LookupByIsbnAsync_GoogleBooksDescription_IsCleanedAndSourced()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""
                { "items": [ { "volumeInfo": { "title": "The Hobbit", "description": "A hobbit<br>sets out." } } ] }
                """)
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("A hobbit\nsets out.", result!.Description);
        Assert.Equal(SynopsisSource.GoogleBooks, result.DescriptionSource);
    }

    [Fact]
    public async Task LookupByIsbnAsync_TroveAbstract_IsCleanedAndSourced()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }"""),
            ["trove.nla.gov.au"] = OkJson("""
                { "category": [ { "code": "book", "records": { "total": 1, "work": [
                  { "title": "The Hobbit", "abstract": "A hobbit &amp; a dragon." } ] } } ] }
                """)
        };

        var result = await CreateService(handler, troveKey: "present").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Equal("A hobbit & a dragon.", result!.Description);
        Assert.Equal(SynopsisSource.Trove, result.DescriptionSource);
    }

    [Fact]
    public async Task LookupByIsbnAsync_NoDescriptionAnywhere_LeavesItNull()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [ { "volumeInfo": { "title": "The Hobbit" } } ] }""")
        };

        var result = await CreateService(handler, troveKey: "").LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.Null(result!.Description);
        Assert.Equal(SynopsisSource.None, result.DescriptionSource);
    }

    [Fact]
    public async Task LookupByIsbnAsync_UpgradesGoogleBooksHttpCoverToHttps()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/api/books"] = OkJson("{}"),
            ["googleapis.com/books/v1/volumes"] = OkJson("""
                {
                  "items": [
                    {
                      "volumeInfo": {
                        "title": "Google Title",
                        "imageLinks": { "thumbnail": "http://books.google.com/books/content?id=abc&printsec=frontcover&img=1&zoom=1" }
                      }
                    }
                  ]
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "");
        var result = await svc.LookupByIsbnAsync(Isbn, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("https://books.google.com/books/content?id=abc&printsec=frontcover&img=1&zoom=1", result!.CoverUrl);
    }

    [Theory]
    // Plain name, no order.
    [InlineData("Discworld", "Discworld", null, null)]
    // Common Open Library separator patterns.
    [InlineData("Discworld -- 5", "Discworld", 5, "5")]
    [InlineData("Discworld #5", "Discworld", 5, "5")]
    [InlineData("Foundation series ; bk. 1", "Foundation series", 1, "1")]
    [InlineData("The Lord of the Rings ;, pt. 1", "The Lord of the Rings", 1, "1")]
    // Trailing-space-then-number fallback.
    [InlineData("Discworld 5", "Discworld", 5, "5")]
    // Non-integer order — name extracted, integer null, raw preserved
    // (per the revised Q3 default: don't truncate, surface raw for manual use).
    [InlineData("Discworld -- 5.5", "Discworld", null, "5.5")]
    [InlineData("Stormlight Archive #4.5", "Stormlight Archive", null, "4.5")]
    // Whitespace + edge cases.
    [InlineData("  Discworld  ", "Discworld", null, null)]
    public void ParseOpenLibrarySeries_HandlesCommonShapes(string raw, string? expectedName, int? expectedNumber, string? expectedRaw)
    {
        var (name, number, numberRaw) = BookLookupService.ParseOpenLibrarySeries([raw]);

        Assert.Equal(expectedName, name);
        Assert.Equal(expectedNumber, number);
        Assert.Equal(expectedRaw, numberRaw);
    }

    [Fact]
    public void ParseOpenLibrarySeries_ReturnsNull_WhenInputIsMissingOrEmpty()
    {
        Assert.Equal((null, (int?)null, null), BookLookupService.ParseOpenLibrarySeries(null));
        Assert.Equal((null, (int?)null, null), BookLookupService.ParseOpenLibrarySeries([]));
        Assert.Equal((null, (int?)null, null), BookLookupService.ParseOpenLibrarySeries(["", "   "]));
    }

    [Fact]
    public void ParseOpenLibrarySeries_TakesFirstNonEmptyEntry_WhenMultiple()
    {
        // Open Library sometimes returns multiple `series` strings — varies in
        // quality, so we trust the first non-empty entry.
        var (name, _, _) = BookLookupService.ParseOpenLibrarySeries(["Foundation series", "Foundation"]);
        Assert.Equal("Foundation series", name);
    }

    [Fact]
    public async Task GetAuthorWorksAsync_AsksOpenLibraryForTheAuthorPhrase_AndMapsTheDocs()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson("""
                {
                  "docs": [
                    { "key": "/works/OL2W", "title": "Small Gods", "first_publish_year": 1992, "edition_count": 60 },
                    { "key": "/works/OL1W", "title": "The Colour of Magic", "first_publish_year": 1983, "edition_count": 90, "cover_i": 123 },
                    { "title": "No key, so no work" }
                  ]
                }
                """)
        };

        var svc = CreateService(handler, troveKey: "");
        var works = await svc.GetAuthorWorksAsync("  Martin \"Doc\" Grant ", CancellationToken.None);

        var request = Uri.UnescapeDataString(Assert.Single(handler.Requests));
        Assert.Contains("q=author:\"Martin \\\"Doc\\\" Grant\"", request);
        Assert.Contains("limit=100", request);
        Assert.Contains("fields=key,title,first_publish_year,edition_count,cover_i", request);
        Assert.Contains("sort=editions", request);
        Assert.Equal(
            new[]
            {
                new OnlineAuthorWork("/works/OL1W", "The Colour of Magic", 1983, "https://covers.openlibrary.org/b/id/123-M.jpg", 90, null),
                new OnlineAuthorWork("/works/OL2W", "Small Gods", 1992, null, 60, null),
            },
            works);
    }

    [Fact]
    public async Task SearchByTitleAuthorAsync_MakesOneRequest_AsksForEditionDetail_AndMapsWorks()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson("""
                {
                  "docs": [
                    {
                      "key": "/works/OL1W", "title": "The Colour of Magic", "subtitle": " A Discworld Novel ",
                      "author_name": ["Terry Pratchett"], "first_publish_year": 1983, "edition_count": 90, "cover_i": 123,
                      "publisher": ["Corgi", "corgi ", "", "Colin Smythe"], "publish_year": [1989, 1983, 2014]
                    },
                    { "key": "/works/OL2W", "title": "The Light Fantastic" }
                  ]
                }
                """)
        };

        var candidates = await CreateService(handler, troveKey: "").SearchByTitleAuthorAsync("Colour of Magic", "Pratchett", CancellationToken.None);

        var request = Uri.UnescapeDataString(Assert.Single(handler.Requests));
        Assert.Contains("fields=key,title,subtitle,author_name,first_publish_year,edition_count,cover_i,publisher,publish_year", request);
        Assert.Equal(2, candidates.Count);
        Assert.All(candidates, c => Assert.False(c.IsEdition));
        var detailed = candidates[0];
        Assert.Equal("A Discworld Novel", detailed.Subtitle);
        Assert.Equal(new[] { "Corgi", "Colin Smythe" }, detailed.Publishers);
        Assert.Equal(1983, detailed.EarliestEditionYear);
        Assert.Equal(2014, detailed.LatestEditionYear);
        Assert.Equal(90, detailed.EditionCount);
        var bare = candidates[1];
        Assert.Null(bare.Subtitle);
        Assert.Empty(bare.Publishers!);
        Assert.Null(bare.EarliestEditionYear);
        Assert.Null(bare.LatestEditionYear);
    }

    private static string SearchDocs(int count) =>
        "{ \"docs\": [" + string.Join(",", Enumerable.Range(1, count).Select(i =>
            $"{{ \"key\": \"/works/OL{i}W\", \"title\": \"Mort\", \"author_name\": [\"Terry Pratchett\"], \"first_publish_year\": 1987, \"edition_count\": 9, \"cover_i\": 7 }}")) + "] }";

    [Fact]
    public async Task SearchByTitleAuthorAsync_WhenEditionsExist_StillReturnsWorksOnly()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(2)),
            ["/works/OL1W/editions.json"] = OkJson("""{ "entries": [ { "key": "/books/OL1M", "title": "Mort" } ] }"""),
        };

        var candidates = await CreateService(handler, troveKey: "").SearchByTitleAuthorAsync("Mort", "Pratchett", CancellationToken.None);

        Assert.Single(handler.Requests);
        Assert.Equal(["/works/OL1W", "/works/OL2W"], candidates.Select(c => c.WorkKey));
        Assert.All(candidates, c => Assert.False(c.IsEdition));
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_FetchesEditionsOfOnlyTheTopThreeWorks()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(5)),
            ["googleapis.com/books/v1/volumes"] = OkJson("""{ "items": [] }"""),
        };
        for (var i = 1; i <= 5; i++)
        {
            handler[$"/works/OL{i}W/editions.json?limit=50"] = OkJson($$"""{ "entries": [ { "key": "/books/OL{{i}}M", "title": "Mort", "publishers": ["Gollancz"] } ] }""");
        }

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(1 + BookLookupService.EditionWorksCap, handler.Requests.Count(r => r.Contains("openlibrary.org")));
        Assert.Single(handler.Requests, r => r.Contains("googleapis.com"));
        Assert.DoesNotContain(handler.Requests, r => r.Contains("trove.nla.gov.au"));
        Assert.Equal(["/books/OL1M", "/books/OL2M", "/books/OL3M"], candidates.Where(c => c.IsEdition).Select(c => c.EditionKey));
        Assert.Equal(["/works/OL4W", "/works/OL5W"], candidates.Where(c => !c.IsEdition).Select(c => c.WorkKey));
        Assert.All(candidates.Take(3), c => Assert.True(c.IsEdition));
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_MapsAnEditionToACandidate()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(1)),
            ["/works/OL1W/editions.json"] = OkJson("""
                { "entries": [
                  { "key": "/books/OL9M", "title": "Mort", "publishers": [" Gollancz ", "gollancz"],
                    "publish_date": "March 1963", "physical_format": "Hardcover", "edition_name": " 2nd edition ", "covers": [555] },
                  { "key": "/books/OL10M", "publishers": ["Corgi"], "publish_date": "n.d." },
                  { "key": "/books/OL11M" }
                ] }
                """)
        };

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(2, candidates.Count);
        var edition = candidates[0];
        Assert.Equal("/works/OL1W", edition.WorkKey);
        Assert.Equal("/books/OL9M", edition.EditionKey);
        Assert.Equal("Mort", edition.Title);
        Assert.Equal("Terry Pratchett", edition.Author);
        Assert.Equal(new[] { "Gollancz" }, edition.Publishers);
        Assert.Equal(1963, edition.EarliestEditionYear);
        Assert.Equal(1963, edition.LatestEditionYear);
        Assert.Equal(1987, edition.FirstPublishYear);
        Assert.Null(edition.EditionCount);
        Assert.Equal("Hardcover", edition.Format);
        Assert.Equal("2nd edition", edition.EditionStatement);
        Assert.Equal(2, edition.EditionNumber);
        Assert.Equal("https://covers.openlibrary.org/b/id/555-M.jpg", edition.CoverUrl);
        Assert.Equal("https://openlibrary.org/works/OL1W/editions", edition.OpenLibraryUrl);
        var noCover = candidates[1];
        Assert.Equal("Mort", noCover.Title);
        Assert.Equal("https://covers.openlibrary.org/b/id/7-M.jpg", noCover.CoverUrl);
        Assert.Null(noCover.EarliestEditionYear);
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_AFailedEditionsRequestLeavesThatWorkAsAWorkCandidate()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(2)),
            ["/works/OL1W/editions.json"] = new HttpResponseMessage(HttpStatusCode.InternalServerError),
            ["/works/OL2W/editions.json"] = OkJson("""{ "entries": [ { "key": "/books/OL2M", "title": "Mort" } ] }"""),
        };

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(2, candidates.Count);
        Assert.Equal("/books/OL2M", candidates[0].EditionKey);
        Assert.False(candidates[1].IsEdition);
        Assert.Equal("/works/OL1W", candidates[1].WorkKey);
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_KeepsTheBestFiveEditionsForTheHints()
    {
        var entries = string.Join(",", Enumerable.Range(1, 8).Select(i =>
            $"{{ \"key\": \"/books/OL{i}M\", \"title\": \"Mort\", \"publish_date\": \"{(i == 7 ? 1963 : 1970 + i)}\" }}"));
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(1)),
            ["/works/OL1W/editions.json"] = OkJson($"{{ \"entries\": [{entries}] }}"),
        };
        var hints = new BookCandidateHints("Mort", "Terry Pratchett", null, 1963, null);

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", hints, CancellationToken.None);

        Assert.Equal(BookLookupService.EditionsPerWork, candidates.Count);
        Assert.Equal("/books/OL7M", candidates[0].EditionKey);
    }

    private const string OneOpenLibraryEdition = """
        { "entries": [ { "key": "/books/OL9M", "title": "Mort", "publishers": ["Gollancz"], "publish_date": "1987", "isbn_13": ["9780575040878"] } ] }
        """;

    private const string GoogleVolumes = """
        { "items": [
          { "id": "gbDup", "volumeInfo": { "title": "Mort", "authors": ["Terry Pratchett"], "publisher": "Other House", "publishedDate": "1987-10-01",
              "printType": "BOOK", "industryIdentifiers": [ { "type": "ISBN_10", "identifier": "0575040874" }, { "type": "ISBN_13", "identifier": "978-0575040878" } ] } },
          { "id": "gbDupTitle", "volumeInfo": { "title": "MORT!", "publisher": "GOLLANCZ", "publishedDate": "1987", "printType": "BOOK" } },
          { "id": "gbNew", "volumeInfo": { "title": "Mort", "subtitle": "A Novel", "authors": ["Terry Pratchett"], "publisher": "Corgi", "publishedDate": "1988",
              "printType": "BOOK", "imageLinks": { "thumbnail": "http://books.google.com/c.jpg" },
              "industryIdentifiers": [ { "type": "ISBN_13", "identifier": "9780552131063" } ] } },
          { "id": "gbMagazine", "volumeInfo": { "title": "Mort", "printType": "MAGAZINE" } }
        ] }
        """;

    private const string TroveWorks = """
        { "category": [ { "code": "book", "records": { "total": 2, "work": [
          { "id": "123", "title": "Mort", "contributor": ["Pratchett, Terry"], "issued": "1989" },
          { "title": "No id" }
        ] } } ] }
        """;

    private static FakeHandler ThreeCatalogues() => new()
    {
        ["openlibrary.org/search.json"] = OkJson(SearchDocs(1)),
        ["/works/OL1W/editions.json"] = OkJson(OneOpenLibraryEdition),
        ["googleapis.com/books/v1/volumes"] = OkJson(GoogleVolumes),
        ["trove.nla.gov.au"] = OkJson(TroveWorks),
    };

    [Fact]
    public async Task SearchEditionCandidatesAsync_MergesTheThreeCataloguesAndNamesTheirSources()
    {
        var handler = ThreeCatalogues();

        var candidates = await CreateService(handler, troveKey: "key").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(["Google Books", "Open Library", "Trove"], candidates.Select(c => c.Source).Distinct().Order());
        var google = Assert.Single(candidates, c => c.Source == "Google Books");
        Assert.Equal("gb:gbNew", google.EditionKey);
        Assert.True(google.IsEdition);
        Assert.Equal("", google.WorkKey);
        Assert.Null(google.OpenLibraryUrl);
        Assert.Equal("A Novel", google.Subtitle);
        Assert.Equal(new[] { "Corgi" }, google.Publishers);
        Assert.Equal(1988, google.EarliestEditionYear);
        Assert.Equal("9780552131063", google.Isbn);
        Assert.Equal("https://books.google.com/c.jpg", google.CoverUrl);
        var trove = Assert.Single(candidates, c => c.Source == "Trove");
        Assert.Equal("trove:123", trove.EditionKey);
        Assert.Equal("Pratchett, Terry", trove.Author);
        Assert.Equal(1989, trove.EarliestEditionYear);
        Assert.Equal("/books/OL9M", Assert.Single(candidates, c => c.Source == "Open Library").EditionKey);
        Assert.Equal(3, candidates.Count);
        Assert.Contains(handler.Requests, r => Uri.UnescapeDataString(r).Contains("q=intitle:\"Mort\" inauthor:\"Pratchett\"&maxResults=10"));
        Assert.Contains(handler.Requests, r => Uri.UnescapeDataString(r).Contains("title:\"Mort\" AND creator:\"Pratchett\""));
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_DropsDuplicatesByIsbnAndByTitlePublisherYear_KeepingOpenLibrarys()
    {
        var candidates = await CreateService(ThreeCatalogues(), troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.DoesNotContain(candidates, c => c.EditionKey is "gb:gbDup" or "gb:gbDupTitle");
        Assert.Contains(candidates, c => c.EditionKey == "/books/OL9M" && c.Source == "Open Library");
        Assert.Contains(candidates, c => c.EditionKey == "gb:gbNew");
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_KeepsTwoOpenLibraryPrintingsWithTheSameTitlePublisherAndYear()
    {
        var handler = ThreeCatalogues();
        handler["/works/OL1W/editions.json"] = OkJson("""
            { "entries": [
              { "key": "/books/OL9M", "title": "Mort", "publishers": ["Gollancz"], "publish_date": "1987", "physical_format": "Hardcover" },
              { "key": "/books/OL10M", "title": "Mort", "publishers": ["Gollancz"], "publish_date": "1987", "physical_format": "Paperback" }
            ] }
            """);

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Contains(candidates, c => c.EditionKey == "/books/OL9M");
        Assert.Contains(candidates, c => c.EditionKey == "/books/OL10M");
        Assert.DoesNotContain(candidates, c => c.EditionKey == "gb:gbDupTitle");
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_FiveIdenticalOpenLibraryRecordsWithoutAnIsbn_ShowAsOneRow()
    {
        var entries = string.Join(",", Enumerable.Range(1, 5).Select(i =>
            $$"""{ "key": "/books/OL{{i}}M", "title": "Poems", "publishers": ["Effingham Wilson"], "publish_date": "1827" }"""));
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(1)),
            ["/works/OL1W/editions.json"] = OkJson($$"""{ "entries": [{{entries}}] }"""),
        };

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Poems", "Tennyson", null, CancellationToken.None);

        var poems = Assert.Single(candidates, c => c.IsEdition);
        Assert.Equal("/books/OL1M", poems.EditionKey);
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_TwoRecordsWithoutAnIsbnDifferingOnlyInFormat_BothStay()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/search.json"] = OkJson(SearchDocs(1)),
            ["/works/OL1W/editions.json"] = OkJson("""
                { "entries": [
                  { "key": "/books/OL1M", "title": "Poems", "publishers": ["Effingham Wilson"], "publish_date": "1827", "physical_format": "Hardcover" },
                  { "key": "/books/OL2M", "title": "Poems", "publishers": ["Effingham Wilson"], "publish_date": "1827", "physical_format": "Paperback" }
                ] }
                """),
        };

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Poems", "Tennyson", null, CancellationToken.None);

        Assert.Equal(["/books/OL1M", "/books/OL2M"], candidates.Where(c => c.IsEdition).Select(c => c.EditionKey).Order());
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_ScopesEveryWordOfATwoWordTitleAndAuthorInTheGoogleBooksQuery()
    {
        var handler = ThreeCatalogues();

        await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Small Gods", "Terry Pratchett", null, CancellationToken.None);

        var google = Assert.Single(handler.Requests, r => r.Contains("googleapis.com"));
        Assert.Contains("q=intitle:\"Small Gods\" inauthor:\"Terry Pratchett\"&maxResults=10", Uri.UnescapeDataString(google));
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_WithoutATroveKey_DoesNotAskTrove()
    {
        var handler = ThreeCatalogues();

        var candidates = await CreateService(handler, troveKey: "").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.DoesNotContain(handler.Requests, r => r.Contains("trove.nla.gov.au"));
        Assert.DoesNotContain(candidates, c => c.Source == "Trove");
    }

    [Theory]
    [InlineData("openlibrary.org/search.json", "Google Books", "Trove")]
    [InlineData("googleapis.com/books/v1/volumes", "Open Library", "Trove")]
    [InlineData("trove.nla.gov.au", "Open Library", "Google Books")]
    public async Task SearchEditionCandidatesAsync_ACatalogueReturningAnErrorLeavesTheOthers(string failing, string other1, string other2)
    {
        var handler = ThreeCatalogues();
        handler[failing] = new HttpResponseMessage(HttpStatusCode.InternalServerError);

        var candidates = await CreateService(handler, troveKey: "key").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(new[] { other1, other2 }.Order(), candidates.Select(c => c.Source).Distinct().Order());
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_ACatalogueThrowingAtTheTransportLeavesTheOthers()
    {
        var handler = ThreeCatalogues();
        handler.ThrowsFor = ("googleapis.com", new HttpRequestException("connection reset"));

        var candidates = await CreateService(handler, troveKey: "key").SearchEditionCandidatesAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(["Open Library", "Trove"], candidates.Select(c => c.Source).Distinct().Order());
    }

    [Fact]
    public async Task SearchEditionCandidatesAsync_TheCallersCancellationStillPropagates()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService(ThreeCatalogues(), troveKey: "key").SearchEditionCandidatesAsync("Mort", "Pratchett", null, cts.Token));
    }

    [Fact]
    public async Task SearchEditionsAsync_EveryCatalogueFailing_NamesThemAll()
    {
        var handler = ThreeCatalogues();
        handler["openlibrary.org/search.json"] = new HttpResponseMessage(HttpStatusCode.InternalServerError);
        handler["googleapis.com/books/v1/volumes"] = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        handler["trove.nla.gov.au"] = new HttpResponseMessage(HttpStatusCode.BadGateway);

        var result = await CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Empty(result.Candidates);
        Assert.Empty(result.AnsweredCatalogues);
        Assert.Equal(["Google Books", "Open Library", "Trove"], result.FailedCatalogues.Order());
    }

    [Fact]
    public async Task SearchEditionsAsync_SomeCataloguesFailing_NamesOnlyThose()
    {
        var handler = ThreeCatalogues();
        handler["googleapis.com/books/v1/volumes"] = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        var result = await CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(["Google Books"], result.FailedCatalogues);
        Assert.Equal(["Open Library", "Trove"], result.AnsweredCatalogues.Order());
        Assert.Equal(["Open Library", "Trove"], result.Candidates.Select(c => c.Source).Distinct().Order());
    }

    [Fact]
    public async Task SearchEditionsAsync_AllAnswering_NamesNoFailureAndTroveWithoutAKeyIsNotAsked()
    {
        var result = await CreateService(ThreeCatalogues(), troveKey: "").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Empty(result.FailedCatalogues);
        Assert.Equal(["Google Books", "Open Library"], result.AnsweredCatalogues.Order());
        Assert.NotEmpty(result.Candidates);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task SearchEditionsAsync_ATransientFailureIsRetriedOnceAndCanSucceed(HttpStatusCode first)
    {
        var handler = ThreeCatalogues();
        handler.AnswerOnceWith("googleapis.com/books/v1/volumes", new HttpResponseMessage(first));

        var result = await CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Empty(result.FailedCatalogues);
        Assert.Contains(result.Candidates, c => c.Source == "Google Books");
        Assert.Equal(2, handler.Requests.Count(r => r.Contains("googleapis.com")));
    }

    [Fact]
    public async Task SearchEditionsAsync_AFailureThatStaysIsAskedTwiceAndNoMore()
    {
        var handler = ThreeCatalogues();
        handler.ThrowsFor = ("googleapis.com", new HttpRequestException("connection reset"));

        var result = await CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(["Google Books"], result.FailedCatalogues);
        Assert.Equal(2, handler.Requests.Count(r => r.Contains("googleapis.com")));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task SearchEditionsAsync_AClientErrorIsNotRetried(HttpStatusCode status)
    {
        var handler = ThreeCatalogues();
        handler["googleapis.com/books/v1/volumes"] = new HttpResponseMessage(status);

        var result = await CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, CancellationToken.None);

        Assert.Equal(["Google Books"], result.FailedCatalogues);
        Assert.Single(handler.Requests, r => r.Contains("googleapis.com"));
    }

    [Fact]
    public async Task SearchEditionsAsync_TheCallersCancellationIsNotRetried()
    {
        using var cts = new CancellationTokenSource();
        var handler = ThreeCatalogues();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CreateService(handler, troveKey: "key").SearchEditionsAsync("Mort", "Pratchett", null, cts.Token));

        Assert.True(handler.Requests.Count <= 3);
    }

    [Fact]
    public async Task SearchByTitleAuthorAsync_NeverAsksGoogleBooksOrTrove()
    {
        var handler = ThreeCatalogues();

        await CreateService(handler, troveKey: "key").SearchByTitleAuthorAsync("Mort", "Pratchett", CancellationToken.None);

        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("1963", 1963)]
    [InlineData("March 1963", 1963)]
    [InlineData("Oct 12, 1963", 1963)]
    [InlineData("12345", null)]
    [InlineData("n.d.", null)]
    [InlineData("1200", null)]
    [InlineData(null, null)]
    public void ParsePublishYear_TakesTheFirstPlausibleYear(string? date, int? expected) =>
        Assert.Equal(expected, BookLookupService.ParsePublishYear(date));

    [Fact]
    public async Task GetAuthorWorksAsync_ProviderError_ReturnsEmpty()
    {
        var handler = new FakeHandler { ["openlibrary.org/search.json"] = new HttpResponseMessage(HttpStatusCode.InternalServerError) };

        var works = await CreateService(handler, troveKey: "").GetAuthorWorksAsync("Terry Pratchett", CancellationToken.None);

        Assert.Empty(works);
    }

    [Fact]
    public async Task GetAuthorWorksAsync_TransportException_ReturnsEmpty()
    {
        var handler = new FakeHandler { Throws = new HttpRequestException("connection reset") };

        var works = await CreateService(handler, troveKey: "").GetAuthorWorksAsync("Terry Pratchett", CancellationToken.None);

        Assert.Empty(works);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetAuthorWorksAsync_BlankAuthor_MakesNoRequest(string author)
    {
        var handler = new FakeHandler();

        var works = await CreateService(handler, troveKey: "").GetAuthorWorksAsync(author, CancellationToken.None);

        Assert.Empty(works);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetWorkEditionsAsync_AsksForTheWorksEditions_AndMapsTheEntries()
    {
        var handler = new FakeHandler
        {
            ["openlibrary.org/works/OL45804W/editions.json"] = OkJson("""
                {
                  "entries": [
                    {
                      "title": "Mort",
                      "publishers": ["Corgi", "Transworld"],
                      "publish_date": "1988",
                      "physical_format": "Paperback",
                      "isbn_10": ["0-552-13106-x"],
                      "isbn_13": ["978-0-552-13106-3"],
                      "covers": [8231432]
                    },
                    {
                      "title": "Mort",
                      "publishers": ["Gollancz"],
                      "isbn_10": ["057503 9123"],
                      "covers": [-1]
                    },
                    { "title": "Mort (book club)", "publishers": ["Book Club Associates"], "publish_date": "Nov 1987" },
                    { "title": "Mort, no publisher" },
                    { "publishers": ["Nobody"] }
                  ]
                }
                """)
        };

        var editions = await CreateService(handler, troveKey: "").GetWorkEditionsAsync("/works/OL45804W", CancellationToken.None);

        Assert.Equal("https://openlibrary.org/works/OL45804W/editions.json?limit=50", Assert.Single(handler.Requests));
        Assert.Equal(
            new[]
            {
                new OnlineEdition("9780552131063", "Mort", "Corgi", "1988", "Paperback",
                    "https://covers.openlibrary.org/b/id/8231432-M.jpg", null),
                new OnlineEdition("0575039123", "Mort", "Gollancz", null, null,
                    "https://covers.openlibrary.org/b/isbn/0575039123-M.jpg", null),
                new OnlineEdition(null, "Mort (book club)", "Book Club Associates", "Nov 1987", null, null, null),
            },
            editions);
    }

    [Fact]
    public async Task GetWorkEditionsAsync_UpperCasesAnIsbn10CheckDigit()
    {
        var handler = new FakeHandler
        {
            ["editions.json"] = OkJson("""{ "entries": [ { "isbn_10": ["0-552-13106-x"] } ] }""")
        };

        var editions = await CreateService(handler, troveKey: "").GetWorkEditionsAsync("/works/OL1W", CancellationToken.None);

        Assert.Equal("055213106X", Assert.Single(editions).Isbn);
    }

    [Theory]
    [InlineData("")]
    [InlineData("OL45804W")]
    [InlineData("/works/OL45804M")]
    [InlineData("/works/OL45804W\n")]
    [InlineData("/works/OL45804W/../../authors")]
    public async Task GetWorkEditionsAsync_MalformedKey_MakesNoRequest(string workKey)
    {
        var handler = new FakeHandler();

        var editions = await CreateService(handler, troveKey: "").GetWorkEditionsAsync(workKey, CancellationToken.None);

        Assert.Empty(editions);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task GetWorkEditionsAsync_ProviderError_ReturnsEmpty()
    {
        var handler = new FakeHandler { ["editions.json"] = new HttpResponseMessage(HttpStatusCode.InternalServerError) };

        var editions = await CreateService(handler, troveKey: "").GetWorkEditionsAsync("/works/OL45804W", CancellationToken.None);

        Assert.Empty(editions);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task GetWorkEditionsAsync_TransportException_ReturnsEmpty()
    {
        var handler = new FakeHandler { Throws = new HttpRequestException("connection reset") };

        var editions = await CreateService(handler, troveKey: "").GetWorkEditionsAsync("/works/OL45804W", CancellationToken.None);

        Assert.Empty(editions);
    }

    private static BookLookupService CreateService(FakeHandler handler, string troveKey)
    {
        var http = new HttpClient(handler);
        var options = Options.Create(new TroveOptions { ApiKey = troveKey });
        return new BookLookupService(http, NullLogger<BookLookupService>.Instance, options);
    }

    private static HttpResponseMessage OkJson(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, HttpResponseMessage> _routes = new();
        public List<string> Requests { get; } = [];

        // Set to make every request fail at the transport, as a dropped
        // connection would, rather than with a status code.
        public Exception? Throws { get; init; }

        // Makes only the requests whose URL contains the substring fail.
        public (string UrlSubstring, Exception Exception)? ThrowsFor { get; set; }

        public HttpResponseMessage this[string urlSubstring]
        {
            set => _routes[urlSubstring] = value;
        }

        private readonly List<(string UrlSubstring, HttpResponseMessage Response)> _once = [];

        // Answers the next request whose URL contains the substring with this
        // response, before the route (if any) takes over.
        public void AnswerOnceWith(string urlSubstring, HttpResponseMessage response) =>
            _once.Add((urlSubstring, response));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";
            lock (Requests) Requests.Add(url);
            if (Throws is not null) throw Throws;
            if (ThrowsFor is { } failing && url.Contains(failing.UrlSubstring, StringComparison.OrdinalIgnoreCase)) throw failing.Exception;
            lock (_once)
            {
                var queued = _once.FindIndex(o => url.Contains(o.UrlSubstring, StringComparison.OrdinalIgnoreCase));
                if (queued >= 0)
                {
                    var first = _once[queued].Response;
                    _once.RemoveAt(queued);
                    return Task.FromResult(first);
                }
            }
            foreach (var (substring, response) in _routes)
            {
                if (url.Contains(substring, StringComparison.OrdinalIgnoreCase))
                {
                    return Task.FromResult(response);
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
