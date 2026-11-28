using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;

namespace BookTracker.Data.Models;

// One change the AI tidy-up suggests, waiting for a yes or no on /tidy: what it
// is about (Kind and SubjectKey, e.g. "book:12"), the before and after as
// display text, why, how sure the model was, and the JSON payload the kind's
// applier acts on when the proposal is accepted.
//
// Fingerprint is the hex SHA-256 of the kind, the subject key and the payload.
// It is unique per kind and the row outlives its decision, so a proposal that
// was rejected (or accepted) is never recorded again. A subject has at most one
// waiting proposal per kind (a filtered unique index enforces it).
//
// No relation to any aggregate; bookkeeping like AiUsage and CoverMirrorState,
// so a proposal never bumps Book.UpdatedAt. Created only through Create and
// decided only through Accept and Reject: the setters are private and EF
// materialises through them.
public class TidyProposal
{
    public const int SubjectKeyMaxLength = 100;
    public const int SubjectLabelMaxLength = 300;
    public const int ValueMaxLength = 2000;
    public const int ReasonMaxLength = 500;
    public const int FingerprintLength = 64;
    public const int MinConfidence = 0;
    public const int MaxConfidence = 100;

    // EF materialisation, and Create.
    private TidyProposal() { }

    public int Id { get; private set; }

    public int RunId { get; private set; }

    public TidyProposalKind Kind { get; private set; }

    /// <summary>Names what the proposal changes, as "type:id" ("book:12",
    /// "genre:4"); the applier reads the id back from it.</summary>
    [Required, MaxLength(SubjectKeyMaxLength)]
    public string SubjectKey { get; private set; } = string.Empty;

    /// <summary>What the reviewer sees as the subject: a book title, a genre
    /// name.</summary>
    [Required, MaxLength(SubjectLabelMaxLength)]
    public string SubjectLabel { get; private set; } = string.Empty;

    /// <summary>The subject as it stands, as display text; empty when there is
    /// nothing yet (a book with no genres).</summary>
    [Required, MaxLength(ValueMaxLength)]
    public string CurrentValue { get; private set; } = string.Empty;

    [Required, MaxLength(ValueMaxLength)]
    public string ProposedValue { get; private set; } = string.Empty;

    /// <summary>JSON for the kind's applier; its shape belongs to that
    /// applier. Never shown.</summary>
    [Required]
    public string Payload { get; private set; } = string.Empty;

    [Required, MaxLength(ReasonMaxLength)]
    public string Reason { get; private set; } = string.Empty;

    /// <summary>How sure the model was, 0 to 100.</summary>
    public int Confidence { get; private set; }

    public TidyProposalState State { get; private set; }

    public DateTime CreatedAt { get; private set; }

    /// <summary>When the proposal was accepted or rejected; null while it
    /// waits.</summary>
    public DateTime? DecidedAt { get; private set; }

    [Required, MaxLength(FingerprintLength)]
    public string Fingerprint { get; private set; } = string.Empty;

    /// <summary>A waiting proposal for run <paramref name="runId"/>. The subject
    /// key, label, values and reason are trimmed, and line breaks in the reason
    /// become single spaces so it stays one line; the payload is stored as
    /// given. Throws when the kind is not a defined value, the subject key,
    /// label, proposed value, payload or reason is blank, a text is longer than
    /// its column, or the confidence is outside 0 to 100.</summary>
    public static TidyProposal Create(
        int runId,
        TidyProposalKind kind,
        string subjectKey,
        string subjectLabel,
        string? currentValue,
        string proposedValue,
        string payload,
        string reason,
        int confidence,
        DateTime createdAt)
    {
        if (!Enum.IsDefined(kind))
            throw new DomainRuleException("Unknown tidy-up proposal kind.");
        var key = Required(subjectKey, "subject key", SubjectKeyMaxLength);
        var label = Required(subjectLabel, "subject label", SubjectLabelMaxLength);
        var current = currentValue?.Trim() ?? string.Empty;
        if (current.Length > ValueMaxLength)
            throw new DomainRuleException($"The current value must be at most {ValueMaxLength} characters.");
        var proposed = Required(proposedValue, "proposed value", ValueMaxLength);
        if (string.IsNullOrWhiteSpace(payload))
            throw new DomainRuleException("A tidy-up proposal needs a payload.");
        var oneLineReason = Required(OneLine(reason), "reason", ReasonMaxLength);
        if (confidence is < MinConfidence or > MaxConfidence)
            throw new DomainRuleException($"Confidence must be between {MinConfidence} and {MaxConfidence}.");

        return new TidyProposal
        {
            RunId = runId,
            Kind = kind,
            SubjectKey = key,
            SubjectLabel = label,
            CurrentValue = current,
            ProposedValue = proposed,
            Payload = payload,
            Reason = oneLineReason,
            Confidence = confidence,
            State = TidyProposalState.Waiting,
            CreatedAt = createdAt,
            Fingerprint = ComputeFingerprint(kind, key, payload),
        };
    }

    /// <summary>The lower-case hex SHA-256 of the kind's number, the subject key
    /// and the payload. The key is length-prefixed and the payload comes last,
    /// so no two different triples hash the same input.</summary>
    public static string ComputeFingerprint(TidyProposalKind kind, string subjectKey, string payload)
    {
        var input = $"{(int)kind}|{subjectKey.Length}:{subjectKey}|{payload}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    }

    /// <summary>Marks the proposal accepted at <paramref name="now"/>. Throws
    /// unless it is waiting.</summary>
    public void Accept(DateTime now) => Decide(TidyProposalState.Accepted, now);

    /// <summary>Marks the proposal rejected at <paramref name="now"/>. Throws
    /// unless it is waiting.</summary>
    public void Reject(DateTime now) => Decide(TidyProposalState.Rejected, now);

    private void Decide(TidyProposalState decision, DateTime now)
    {
        if (State != TidyProposalState.Waiting)
            throw new DomainRuleException("This proposal has already been decided.");
        State = decision;
        DecidedAt = now;
    }

    private static string Required(string? value, string name, int maxLength)
    {
        var trimmed = value.TrimToNull()
            ?? throw new DomainRuleException($"A tidy-up proposal needs a {name}.");
        if (trimmed.Length > maxLength)
            throw new DomainRuleException($"The {name} must be at most {maxLength} characters.");
        return trimmed;
    }

    private static string? OneLine(string? text) =>
        text is null
            ? null
            : string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
