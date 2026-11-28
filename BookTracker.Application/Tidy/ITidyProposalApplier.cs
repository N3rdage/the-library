using BookTracker.Data.Models;

namespace BookTracker.Application.Tidy;

/// <summary>What an applier gets of an accepted proposal: its id, its kind,
/// the subject it changes and the JSON payload the applier reads.</summary>
public sealed record TidyProposalToApply(int Id, TidyProposalKind Kind, string SubjectKey, string Payload);

/// <summary>
/// Carries out accepted tidy-up proposals of one <see cref="Kind"/>, by
/// dispatching the existing commands that make that change, so the change goes
/// through the same aggregate methods as the same edit by hand. Throws when the
/// change cannot be made; <see cref="AcceptTidyProposal"/> then leaves the
/// proposal waiting and reports the message.
/// </summary>
/// <remarks>
/// Implementations register by convention: <c>AddApplicationLayer</c> wires
/// every concrete implementer in this assembly as a Scoped
/// <see cref="ITidyProposalApplier"/>, and the accept handlers take them all
/// and pick by kind. One applier per kind.
/// </remarks>
public interface ITidyProposalApplier
{
    TidyProposalKind Kind { get; }

    Task ApplyAsync(TidyProposalToApply proposal, CancellationToken ct);
}
