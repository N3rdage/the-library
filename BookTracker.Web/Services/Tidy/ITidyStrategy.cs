using BookTracker.Application.Tidy;
using BookTracker.Data.Models;

namespace BookTracker.Web.Services.Tidy;

/// <summary>
/// The work of one tidy-up kind, which <see cref="TidyRunner"/> drives one book
/// at a time under the run's limits. Registered in DI as Scoped
/// <see cref="ITidyStrategy"/>s, one per kind; /tidy offers only the kinds that
/// have one. Reads and writes go through <c>IDispatcher</c> and AI calls
/// through <see cref="IAIAssistantService"/>, never a DbContext.
/// </summary>
/// <remarks>
/// <see cref="ExamineAsync"/> makes at most one AI call. The runner checks the
/// run's spend before every book, so that is what keeps a run within one
/// call of its dollar limit.
///
/// A proposal's payload is serialised deterministically, with a fixed property
/// order and no incidental whitespace: the fingerprint hashes the payload as
/// written, and the same suggestion written differently would come back after
/// it was rejected.
/// </remarks>
public interface ITidyStrategy
{
    TidyProposalKind Kind { get; }

    /// <summary>The books this kind looks at, in the order to examine
    /// them.</summary>
    Task<IReadOnlyList<int>> GetBookIdsAsync(CancellationToken ct);

    /// <summary>Examines one book and returns the suggestions for it, none
    /// when it needs nothing.</summary>
    Task<IReadOnlyList<NewTidyProposal>> ExamineAsync(int bookId, CancellationToken ct);
}
