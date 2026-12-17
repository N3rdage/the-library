using BookTracker.Web.Services.Assistant;
using Microsoft.AspNetCore.DataProtection;

namespace BookTracker.Tests.Services;

// The conversation token: it round-trips, and an altered, expired or
// foreign-purpose token is refused.
[Trait("Category", TestCategories.Unit)]
public class AddBookConversationProtectorTests
{
    private readonly IDataProtectionProvider _provider = new EphemeralDataProtectionProvider();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    internal static readonly AddBookAssistantTranscript Transcript = new(
        [
            new TranscriptMessage(TranscriptMessage.UserRole, [new TranscriptBlock(TranscriptBlock.TextKind, "What is this book?")]),
            new TranscriptMessage(TranscriptMessage.AssistantRole, [new TranscriptBlock(TranscriptBlock.TextKind, "Dune, I think.")]),
        ],
        ["r1"]);

    private AddBookConversationProtector Protector(TimeProvider? time = null) => new(_provider, time ?? TimeProvider.System);

    [Fact]
    public void AToken_RoundTripsTheTranscript_AndHidesIt()
    {
        var protector = Protector();

        var token = protector.Protect(Transcript);

        Assert.DoesNotContain("Dune", token);
        Assert.True(protector.TryUnprotect(token, out var restored));
        Assert.Equal(Transcript.CatalogueResultIds, restored.CatalogueResultIds);
        Assert.Equal("Dune, I think.", restored.Messages[1].Blocks[0].Text);
    }

    [Fact]
    public void AnAlteredToken_IsRefused()
    {
        var protector = Protector();
        var token = protector.Protect(Transcript).ToCharArray();
        var middle = token.Length / 2;
        token[middle] = token[middle] == 'A' ? 'B' : 'A';

        Assert.False(protector.TryUnprotect(new string(token), out _));
        Assert.False(protector.TryUnprotect("not a token", out _));
    }

    [Fact]
    public void ATokenUnderAnotherPurpose_IsRefused()
    {
        var foreign = _provider.CreateProtector("BookTracker.Something.Else").ToTimeLimitedDataProtector()
            .Protect(System.Text.Json.JsonSerializer.Serialize(Transcript), DateTimeOffset.UtcNow.AddHours(1));

        Assert.False(Protector().TryUnprotect(foreign, out _));
    }

    [Fact]
    public void AnExpiredToken_IsRefused_AndOneWithinTwoHoursIsNot()
    {
        var expired = Protector(new FixedTime(DateTimeOffset.UtcNow - AddBookConversationProtector.Lifetime - TimeSpan.FromMinutes(1)))
            .Protect(Transcript);
        var fresh = Protector(new FixedTime(DateTimeOffset.UtcNow - AddBookConversationProtector.Lifetime + TimeSpan.FromMinutes(5)))
            .Protect(Transcript);

        Assert.False(Protector().TryUnprotect(expired, out _));
        Assert.True(Protector().TryUnprotect(fresh, out _));
    }
}
