using BookTracker.Data;
using BookTracker.Data.Models;

namespace BookTracker.Tests;

// TidyProposal.Create / Accept / Reject invariants and the fingerprint, no EF.
[Trait("Category", TestCategories.Unit)]
public class TidyProposalTests
{
    private static readonly DateTime Created = new(2026, 11, 28, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Decided = new(2026, 11, 29, 10, 30, 0, DateTimeKind.Utc);

    private static TidyProposal Proposal(
        TidyProposalKind kind = TidyProposalKind.BookGenres,
        string subjectKey = "book:12",
        string payload = """{"genreIds":[4,7]}""",
        int confidence = 80,
        string reason = "Both stories are space opera.",
        string? currentValue = "Science Fiction",
        string subjectLabel = "Foundation") =>
        TidyProposal.Create(
            runId: 3, kind, subjectKey, subjectLabel, currentValue, "Science Fiction, Space Opera",
            payload, reason, confidence, Created);

    [Fact]
    public void Create_storesTrimmedValues_asWaiting_withTheFingerprint()
    {
        var proposal = TidyProposal.Create(
            3, TidyProposalKind.BookGenres, "  book:12 ", " Foundation ", "  ", " Space Opera ",
            """{"genreIds":[4]}""", " Space opera. ", 75, Created);

        Assert.Equal(3, proposal.RunId);
        Assert.Equal(TidyProposalKind.BookGenres, proposal.Kind);
        Assert.Equal("book:12", proposal.SubjectKey);
        Assert.Equal("Foundation", proposal.SubjectLabel);
        Assert.Equal(string.Empty, proposal.CurrentValue);
        Assert.Equal("Space Opera", proposal.ProposedValue);
        Assert.Equal("""{"genreIds":[4]}""", proposal.Payload);
        Assert.Equal("Space opera.", proposal.Reason);
        Assert.Equal(75, proposal.Confidence);
        Assert.Equal(TidyProposalState.Waiting, proposal.State);
        Assert.Equal(Created, proposal.CreatedAt);
        Assert.Null(proposal.DecidedAt);
        Assert.Equal(
            TidyProposal.ComputeFingerprint(TidyProposalKind.BookGenres, "book:12", """{"genreIds":[4]}"""),
            proposal.Fingerprint);
    }

    [Fact]
    public void Create_nullCurrentValue_storesEmpty()
    {
        Assert.Equal(string.Empty, Proposal(currentValue: null).CurrentValue);
    }

    [Fact]
    public void Create_reasonWithLineBreaks_becomesOneLine()
    {
        var proposal = Proposal(reason: "First line.\r\n\n  Second line.\nThird.");

        Assert.Equal("First line. Second line. Third.", proposal.Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void Create_confidenceAtTheEnds_isAllowed(int confidence)
    {
        Assert.Equal(confidence, Proposal(confidence: confidence).Confidence);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void Create_confidenceOutsideZeroToHundred_throws(int confidence)
    {
        Assert.Throws<DomainRuleException>(() => Proposal(confidence: confidence));
    }

    [Fact]
    public void Create_undefinedKind_throws()
    {
        Assert.Throws<DomainRuleException>(() => Proposal(kind: (TidyProposalKind)99));
    }

    [Theory]
    [InlineData("subjectKey")]
    [InlineData("subjectLabel")]
    [InlineData("payload")]
    [InlineData("reason")]
    public void Create_blankRequiredText_throws(string field)
    {
        Assert.Throws<DomainRuleException>(() => field switch
        {
            "subjectKey" => Proposal(subjectKey: "  "),
            "subjectLabel" => Proposal(subjectLabel: ""),
            "payload" => Proposal(payload: " "),
            _ => Proposal(reason: "\n"),
        });
    }

    [Fact]
    public void Create_blankProposedValue_throws()
    {
        Assert.Throws<DomainRuleException>(() => TidyProposal.Create(
            3, TidyProposalKind.BookGenres, "book:12", "Foundation", null, " ", "{}", "Reason.", 50, Created));
    }

    [Fact]
    public void Create_tooLongSubjectKey_throws()
    {
        Assert.Throws<DomainRuleException>(() =>
            Proposal(subjectKey: new string('k', TidyProposal.SubjectKeyMaxLength + 1)));
    }

    [Fact]
    public void Create_tooLongReason_throws()
    {
        Assert.Throws<DomainRuleException>(() =>
            Proposal(reason: new string('r', TidyProposal.ReasonMaxLength + 1)));
    }

    [Fact]
    public void Accept_fromWaiting_setsAcceptedAndDecidedAt()
    {
        var proposal = Proposal();

        proposal.Accept(Decided);

        Assert.Equal(TidyProposalState.Accepted, proposal.State);
        Assert.Equal(Decided, proposal.DecidedAt);
    }

    [Fact]
    public void Reject_fromWaiting_setsRejectedAndDecidedAt()
    {
        var proposal = Proposal();

        proposal.Reject(Decided);

        Assert.Equal(TidyProposalState.Rejected, proposal.State);
        Assert.Equal(Decided, proposal.DecidedAt);
    }

    [Fact]
    public void Accept_or_Reject_onceDecided_throws_andLeavesTheDecision()
    {
        var accepted = Proposal();
        accepted.Accept(Decided);
        var rejected = Proposal();
        rejected.Reject(Decided);

        Assert.Throws<DomainRuleException>(() => accepted.Accept(Decided.AddDays(1)));
        Assert.Throws<DomainRuleException>(() => accepted.Reject(Decided.AddDays(1)));
        Assert.Throws<DomainRuleException>(() => rejected.Accept(Decided.AddDays(1)));
        Assert.Throws<DomainRuleException>(() => rejected.Reject(Decided.AddDays(1)));

        Assert.Equal(TidyProposalState.Accepted, accepted.State);
        Assert.Equal(TidyProposalState.Rejected, rejected.State);
        Assert.Equal(Decided, accepted.DecidedAt);
        Assert.Equal(Decided, rejected.DecidedAt);
    }

    [Fact]
    public void Fingerprint_isStable_forEqualInputs_and64LowerHexChars()
    {
        var first = Proposal();
        var second = Proposal(confidence: 20, reason: "Another reason.", subjectLabel: "Other label");

        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(TidyProposal.FingerprintLength, first.Fingerprint.Length);
        Assert.Matches("^[0-9a-f]{64}$", first.Fingerprint);
    }

    [Fact]
    public void Fingerprint_differs_whenKindSubjectOrPayloadDiffers()
    {
        var baseline = Proposal().Fingerprint;

        Assert.NotEqual(baseline, Proposal(kind: TidyProposalKind.GenreMerge).Fingerprint);
        Assert.NotEqual(baseline, Proposal(subjectKey: "book:13").Fingerprint);
        Assert.NotEqual(baseline, Proposal(payload: """{"genreIds":[4,8]}""").Fingerprint);
    }

    [Fact]
    public void Fingerprint_doesNotConfuseTheSubjectKeyWithThePayload()
    {
        Assert.NotEqual(
            TidyProposal.ComputeFingerprint(TidyProposalKind.Cover, "book:1", "2|x"),
            TidyProposal.ComputeFingerprint(TidyProposalKind.Cover, "book:1|2", "x"));
    }
}
