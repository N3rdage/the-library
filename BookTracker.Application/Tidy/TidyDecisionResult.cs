namespace BookTracker.Application.Tidy;

/// <summary>The outcome of accepting or rejecting one tidy-up proposal. A
/// decision that could not be made (already decided, no applier for the kind,
/// the applier failed) is a result with <see cref="Succeeded"/> false and a
/// user-safe <see cref="Error"/>, not an exception, so "accept all shown" can
/// report each one and carry on.</summary>
public sealed record TidyDecisionResult(int Id, bool Succeeded, string? Error)
{
    public static TidyDecisionResult Success(int id) => new(id, true, null);

    public static TidyDecisionResult Failure(int id, string error) => new(id, false, error);
}
