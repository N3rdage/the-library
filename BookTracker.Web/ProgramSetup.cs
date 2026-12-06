using BookTracker.Application;
using BookTracker.Data;
using BookTracker.Data.Interceptors;
using BookTracker.Web.Api;
using BookTracker.Web.Components;
using BookTracker.Web.Hosting;
using BookTracker.Web.Services;

using BookTracker.Web.Services.Covers;
using BookTracker.Web.Services.Tidy;
using BookTracker.Web.Services.Tidy.Covers;
using BookTracker.Web.Services.Tidy.Genres;
using BookTracker.Web.Services.Tidy.Synopsis;
using BookTracker.Web.Services.Tidy.Works;
using BookTracker.Web.Telemetry;
using BookTracker.Web.ViewModels;
using Microsoft.AspNetCore.HttpsPolicy;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using System.Threading.RateLimiting;
using MudBlazor.Services;
using OpenTelemetry.Trace;

namespace BookTracker.Web;

/// <summary>
/// Extracted from Program.cs's top-level statements so the
/// Playwright test fixture can build a fully-configured
/// WebApplication instance without duplicating the DI / middleware
/// wiring. Program.Main becomes a thin wrapper:
/// build → migrate → run. Tests call Build directly and skip the
/// migrations step (the Testcontainer DB has the schema applied
/// once-per-run via SqlServerContainer.cs).
/// </summary>
public static class ProgramSetup
{
    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        ConfigureServices(builder);
        var app = builder.Build();
        ConfigureMiddleware(app);
        return app;
    }

    public static async Task RunMigrationsAsync(WebApplication app)
    {
        // Dev-only convenience — Program.cs gates this on IsDevelopment
        // so `dotnet watch` doesn't need a separate `dotnet ef database
        // update` step. Staging + prod deploys apply migrations via the
        // `dotnet ef migrations bundle` step in deploy.yml / swap.yml
        // (TODO #21 / PR #275).
        using var scope = app.Services.CreateScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<BookTrackerDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.Database.MigrateAsync();
    }

    /// <summary>
    /// One fixed window shared by every /api/online/* call and by the
    /// provider-calling /api/lookups routes (see OnlineEndpoints): beyond it
    /// the answer is 429, with no queueing.
    /// A request the /api group's filter refuses on these routes (cross-site
    /// or same-site, see ApiGroup) takes no permit: the limiter runs before
    /// the filter, so counting it would let another site use up the window.
    /// </summary>
    internal static void ConfigureRateLimiter(RateLimiterOptions options)
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy(OnlineEndpoints.RateLimitPolicy, context =>
            ApiGroup.IsRefusedOnRateLimitedRoute(context.Request)
                ? RateLimitPartition.GetNoLimiter("refused")
                : RateLimitPartition.GetFixedWindowLimiter("online-lookups", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = OnlineEndpoints.PermitLimit,
                    Window = OnlineEndpoints.RateLimitWindow,
                    QueueLimit = 0,
                }));
    }

    /// <summary>
    /// Enums cross /api as their names. Shared with ApiDocumentTests so the
    /// committed OpenAPI document describes the same wire format.
    /// </summary>
    internal static void ConfigureApiJson(Microsoft.AspNetCore.Http.Json.JsonOptions options) =>
        options.SerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter());

    /// <summary>
    /// HSTS: one year, including subdomains. Preload is deliberately off —
    /// it is a browser preload-list submission, not a header setting, and
    /// is Drew's call. HstsOptionsTests pins this policy.
    /// </summary>
    internal static void ConfigureHsts(HstsOptions options)
    {
        options.MaxAge = TimeSpan.FromDays(365);
        options.IncludeSubDomains = true;
        options.Preload = false;
    }

    /// <summary>
    /// Application Insights 3.x: an OpenTelemetry pipeline with the Azure Monitor
    /// exporter, registered explicitly so structured ILogger output (message-template
    /// properties like {Isbn}) becomes custom dimensions. The connection string comes
    /// from APPLICATIONINSIGHTS_CONNECTION_STRING (set in app-config.bicep). Without
    /// one (local dev, tests) nothing is registered, because the exporter refuses to
    /// start with no connection string. UserActivityProcessor stamps the authenticated
    /// user onto every Activity as enduser.id (Application Insights' authenticated user
    /// id); QueryRedactionProcessor redacts query-string values on the URL tags. Processors
    /// run in the order they are added, so both are registered before the exporter and
    /// their changes are on the Activity before the export processor sees it end.
    /// </summary>
    internal static bool AddApplicationInsights(WebApplicationBuilder builder)
    {
        var connectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]
            ?? builder.Configuration["ApplicationInsights:ConnectionString"];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing
            .AddProcessor<UserActivityProcessor>()
            .AddProcessor<QueryRedactionProcessor>());
        builder.Services.AddApplicationInsightsTelemetry();
        return true;
    }

    private static void ConfigureServices(WebApplicationBuilder builder)
    {
        builder.Services.AddHttpContextAccessor();
        AddApplicationInsights(builder);

        builder.Services.AddRazorComponents()
            .AddInteractiveServerComponents();

        // HSTS policy for the UseHsts() call in ConfigureMiddleware. Without
        // this the framework default ships: 30 days, same host only.
        builder.Services.AddHsts(ConfigureHsts);

        builder.Services.AddRateLimiter(ConfigureRateLimiter);

        // Minimal API JSON: serialize enums as strings, not their
        // underlying integers. Bookshop mode surfaces BookStatus
        // (Unread / Reading / Read) on result cards via the
        // /api/catalog-snapshot endpoint, and the default int
        // serialization rendered every "Read" book as the badge "2".
        // Sets the convention for all future *Endpoints.cs files.
        builder.Services.ConfigureHttpJsonOptions(ConfigureApiJson);

        builder.Services.AddProblemDetails();
        builder.Services.AddApiDocument();

        // MudBlazor — used by the converted pages. Coexists with Bootstrap
        // (both stylesheets loaded in App.razor).
        builder.Services.AddMudServices();

        // Increase SignalR max message size for photo ISBN capture (base64 images).
        builder.Services.AddSignalR(options =>
        {
            options.MaximumReceiveMessageSize = 512 * 1024; // 512KB
        });

        // Blazor Server circuits are long-lived while DbContext is scoped and not
        // thread-safe, so components take IDbContextFactory<T> and create a short-lived
        // context per operation rather than injecting DbContext directly.
        //
        // BookUpdatedAtInterceptor bumps Book.UpdatedAt whenever the Book aggregate
        // changes — backs the `/api/catalog-snapshot?since=<token>` delta query.
        // Stateless, so a single instance is reused across context creations.
        builder.Services.AddDbContextFactory<BookTrackerDbContext>(options =>
            options
                .UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"))
                .AddInterceptors(new BookUpdatedAtInterceptor())
                // Suppress EF's PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning:
                // Book has a soft-delete query filter (DeletedAt == null) and is the required
                // parent of Edition/Tag joins. EF rightly notes that a Book filtered out by
                // the filter would orphan its Editions — but our soft-delete path
                // (BookDetailViewModel.DeleteBookAsync, BookMergeService) hard-removes
                // children before stamping DeletedAt, so a tombstoned Book never has
                // attached Editions in practice. Without this suppression the warning
                // fires on every build and at startup.
                .ConfigureWarnings(w => w.Ignore(
                    CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));

        builder.Services.Configure<TroveOptions>(
            builder.Configuration.GetSection(TroveOptions.SectionName));

        builder.Services.AddHttpClient<IBookLookupService, BookLookupService>(client =>
        {
            // Open Library can be slow under load — 10s was on the edge and caused
            // 2-3 of 5 lookups to time out in real bulk-scan use. 25s gives the
            // upstream APIs more headroom while still capping the worst case so a
            // hung connection doesn't block the UI indefinitely.
            client.Timeout = TimeSpan.FromSeconds(25);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BookTracker/0.1 (+github.com/N3rdage/the-library)");
        });

        builder.Services.AddTransient<SeriesMatchService>();

        // Application layer (command/query handlers). Handlers self-register from
        // inside BookTracker.Application; this host only calls the one extension.
        // See docs/BACKEND-REFACTOR-DESIGN.md.
        builder.Services.AddApplicationLayer();

        // One-shot startup task that re-classifies existing Editions using the
        // richer BookFormat enum (populated from upstream metadata). Idempotent via
        // a MaintenanceLog marker; safe to leave registered after the backfill has
        // run.
        builder.Services.AddHostedService<EditionFormatBackfillService>();

        // Cover storage — mirrors upstream cover URLs (Open Library / Google
        // Books / Trove) into Azure Blob Storage so renders don't depend on
        // upstream latency. Local dev points at Azurite; prod uses a real
        // Storage Account via KV-resolved connection string. Background
        // service handles both initial backfill and ongoing mirroring. The
        // client refuses non-https URLs, IP literals and hosts that resolve to
        // private, loopback or link-local addresses, and follows at most three
        // redirects (see CoverFetchPolicy).
        builder.Services.Configure<CoverStorageOptions>(
            builder.Configuration.GetSection(CoverStorageOptions.SectionName));
        builder.Services.AddHttpClient<IBookCoverStorage, BlobBookCoverStorage>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BookTracker/0.1 (+github.com/N3rdage/the-library)");
        })
        .ConfigurePrimaryHttpMessageHandler(CoverFetchPolicy.CreateHandler);
        builder.Services.AddTransient<ICoverImageDownloader>(sp => sp.GetRequiredService<IBookCoverStorage>());
        builder.Services.AddTransient<CoverPhotoUploader>();
        builder.Services.AddHostedService<CoverMirrorBackgroundService>();

        // /warmup touches the database once per process; this flag is the
        // "once" (see WarmupEndpoints).
        builder.Services.AddSingleton<WarmupState>();

        // /manual and /style: rendered markdown docs, cached per process.
        builder.Services.AddSingleton<IMarkdownDocumentService, MarkdownDocumentService>();

        builder.Services.Configure<AIOptions>(
            builder.Configuration.GetSection(AIOptions.SectionName));
        builder.Services.AddScoped<AIProviderFactory>(sp =>
        {
            var factory = new AIProviderFactory(
                sp.GetRequiredService<IDispatcher>(),
                sp.GetRequiredService<IOptions<AIOptions>>(),
                sp.GetRequiredService<ILoggerFactory>());
            factory.Initialize();
            return factory;
        });
        builder.Services.AddScoped<IAIAssistantService>(sp =>
            sp.GetRequiredService<AIProviderFactory>().GetService());
        builder.Services.AddScoped<BookPhotoMatcher>();

        // AI tidy-up runs, one at a time, carried out by the ITidyStrategy for
        // the run's kind. Strategies register as Scoped ITidyStrategy, one per
        // kind, through AddTidyStrategy, which also records the kind for /tidy
        // to offer without building the strategy.
        builder.Services.AddHostedService<TidyRunner>();
        builder.Services.AddSingleton<TidyRunPricing>();
        builder.Services.AddTidyStrategy<BookGenresTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.BookGenres);
        builder.Services.AddTidyStrategy<GenreMergeTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.GenreMerge);
        builder.Services.AddTidyStrategy<GenreRenameTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.GenreRename);
        builder.Services.AddTidyStrategy<MissingWorksTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.MissingWorks);
        builder.Services.AddTidyStrategy<CoverTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.Cover);
        builder.Services.AddTidyStrategy<WorkSynopsisLookupTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.WorkSynopsisLookup);
        builder.Services.AddTidyStrategy<WorkSynopsisTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.WorkSynopsisTidy);
        builder.Services.AddTidyStrategy<WorkSynopsisSuggestTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.WorkSynopsisSuggest);
        builder.Services.AddTidyStrategy<BookSynopsisSuggestTidyStrategy>(BookTracker.Data.Models.TidyProposalKind.BookSynopsisSuggest);

        // The clock ViewModels take "today" from LoanDates.Today; tests pin it.
        builder.Services.AddSingleton(TimeProvider.System);

        // ViewModels — transient so each component instance gets its own VM.
        builder.Services.AddTransient<HomeViewModel>();
        builder.Services.AddTransient<BookFormViewModel>();
        builder.Services.AddTransient<EditionFormViewModel>();
        builder.Services.AddTransient<CopyFormViewModel>();
        builder.Services.AddTransient<MudGenrePickerViewModel>();
        builder.Services.AddTransient<BookListViewModel>();
        builder.Services.AddTransient<BookAddViewModel>();
        builder.Services.AddTransient<BookDetailViewModel>();
        builder.Services.AddTransient<LendDialogViewModel>();
        builder.Services.AddTransient<RemoveCopyDialogViewModel>();
        builder.Services.AddTransient<BookEditDialogViewModel>();
        builder.Services.AddTransient<WorkEditDialogViewModel>();
        builder.Services.AddTransient<EditionFormDialogViewModel>();
        builder.Services.AddTransient<CopyFormDialogViewModel>();
        builder.Services.AddTransient<BulkAddViewModel>();
        builder.Services.AddTransient<SeriesListViewModel>();
        builder.Services.AddTransient<SeriesEditViewModel>();
        builder.Services.AddTransient<ShelfOrderViewModel>();
        builder.Services.AddTransient<AuthorListViewModel>();
        builder.Services.AddTransient<AuthorDetailViewModel>();
        builder.Services.AddTransient<PublisherListViewModel>();
        builder.Services.AddTransient<GenreListViewModel>();
        builder.Services.AddTransient<WishlistViewModel>();
        builder.Services.AddTransient<LoansViewModel>();
        builder.Services.AddTransient<DuplicatesViewModel>();
        builder.Services.AddTransient<TidyViewModel>();
        builder.Services.AddTransient<AuthorMergeViewModel>();
        builder.Services.AddTransient<WorkMergeViewModel>();
        builder.Services.AddTransient<EditionMergeViewModel>();
        builder.Services.AddScoped<AIAssistantViewModel>();
    }

    private static void ConfigureMiddleware(WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
            app.UseHsts();
        }

        // 404s re-execute through /NotFound so the user lands on the friendly
        // "page wandered off the shelf" view rather than the framework default.
        // Outside the if-block so dev gets the friendly page too — the dev
        // exception page only handles thrown exceptions, not 404s.
        app.UseStatusCodePagesWithReExecute("/NotFound");

        app.UseHttpsRedirection();

        // Baseline security response headers. CSP lives in App.razor as a <meta>
        // tag; the four below need to be HTTP-header-only (meta-tag equivalents
        // are either deprecated or ignored by modern browsers).
        app.Use(async (context, next) =>
        {
            context.Response.Headers["X-Frame-Options"] = "DENY";                     // clickjacking
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";           // MIME sniffing
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            // Deny powerful browser features by default; allow the camera to the
            // same origin only — the /bookshop barcode scanner uses getUserMedia.
            context.Response.Headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=(), payment=()";
            await next();
        });

        app.UseRateLimiter();

        app.UseAntiforgery();

        // The Vue front end under /app/, with its own CSP header (see VueAppHosting).
        app.MapVueApp();

        // MapStaticAssets resolves a manifest file named after the
        // application (BookTracker.Web.staticwebassets.endpoints.json). Test
        // hosts run under the test runner's entry assembly (testhost), so unless they pass
        // --applicationName BookTracker.Web (the browser tests do, together
        // with the Development environment, because interactive pages need
        // _framework/blazor.web.js; see PlaywrightFixture.HostArgs)
        // the file isn't found; hosts that only render or call endpoints
        // need no static assets, so the skip is fine for them.
        try
        {
            app.MapStaticAssets();
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("staticwebassets.endpoints.json"))
        {
            // Expected when running under a test host. Production startup
            // would have the manifest; absence there would be a real bug.
        }

        app.MapRazorComponents<App>()
            .AddInteractiveServerRenderMode();

        // API endpoints (Minimal API). Each domain gets its own
        // *Endpoints.cs class, mapped from ApiGroup.MapApi onto the one
        // /api group that carries the cross-site guard. These endpoints
        // are gated by Easy Auth at the platform layer (configured in
        // infra/modules/app-config.bicep).
        app.MapApi();
        app.MapApiDocument();
        // /warmup is anonymous (excluded from Easy Auth) by design —
        // see WarmupEndpoints.cs and infra/modules/app-config.bicep's
        // `publicPaths` list. Used by Azure's slot-swap warmup probe.
        app.MapWarmupEndpoints();
    }
}
