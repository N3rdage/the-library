using BookTracker.Application;
using BookTracker.Application.Series;
using BookTracker.Data;
using BookTracker.Data.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace BookTracker.Tools.SetImport;

/// <summary>The tool's run: arguments, validate, plan, print. Exit codes: 0 plan printed
/// with no conflict; 1 the file has problems or the plan has a conflict; 2 bad arguments,
/// a refused flag or no connection.</summary>
public static class SetImportRunner
{
    public const string Usage =
        "Usage: dotnet run --project BookTracker.Tools.SetImport -- --file <path>\n"
        + "Reads ConnectionStrings__DefaultConnection from the environment. Without a connection the\n"
        + "file is still validated. --apply (writing) is not available in this build.";

    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error, string? connectionString, CancellationToken ct = default)
    {
        string? file = null;
        var apply = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--file" when i + 1 < args.Length:
                    file = args[++i];
                    break;
                case "--apply":
                    apply = true;
                    break;
                case "--help" or "-h":
                    output.WriteLine(Usage);
                    return 0;
                default:
                    error.WriteLine($"Unknown or incomplete argument \"{args[i]}\".");
                    error.WriteLine(Usage);
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(file))
        {
            error.WriteLine("--file <path> is required.");
            error.WriteLine(Usage);
            return 2;
        }
        if (apply)
        {
            error.WriteLine("--apply is not available in this build: it only reads the file and the database. Nothing was written.");
            return 2;
        }

        var parsed = SetFileParser.ParseFile(file);
        if (!parsed.IsValid)
        {
            error.WriteLine($"{file}: {parsed.Problems.Count} problem(s):");
            foreach (var problem in parsed.Problems) error.WriteLine($"  {problem}");
            return 1;
        }
        var set = parsed.Set!;
        output.WriteLine($"{file}: valid ({set.Volumes.Count} volumes).");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            error.WriteLine("ConnectionStrings__DefaultConnection is not set, so the file was validated but not planned against a database.");
            return 2;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<BookTrackerDbContext>(options => options
            .UseSqlServer(connectionString)
            .AddInterceptors(new BookUpdatedAtInterceptor())
            .ConfigureWarnings(w => w.Ignore(
                CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning)));
        services.AddApplicationLayer();

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        var query = new PlanSetImport(
            set.Series.Name,
            set.Volumes.Select(v => new PlanSetImportVolume(v.Volume, v.Owned, v.Isbn)).ToList());

        SetImportPlan plan;
        try
        {
            plan = await dispatcher.Query(query, ct);
        }
        catch (Exception e) when (e is Microsoft.Data.SqlClient.SqlException or InvalidOperationException)
        {
            error.WriteLine($"Could not read the database: {e.Message}");
            return 2;
        }

        output.WriteLine();
        var conflict = PlanPrinter.Print(set, plan, output);
        if (conflict)
        {
            error.WriteLine("The plan has a conflict; nothing would be written.");
            return 1;
        }
        return 0;
    }
}
