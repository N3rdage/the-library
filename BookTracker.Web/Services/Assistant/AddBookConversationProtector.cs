using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace BookTracker.Web.Services.Assistant;

/// <summary>Turns the assistant's transcript into the opaque <c>conversation</c>
/// token the client carries between turns, and back. The token is encrypted and
/// signed under its own purpose and lasts two hours, so the client can neither
/// read nor alter what the model was told, nor replay an old conversation.</summary>
public sealed class AddBookConversationProtector(IDataProtectionProvider provider, TimeProvider time)
{
    public const string Purpose = "BookTracker.AddBookAssistant.Conversation.v1";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    private readonly ITimeLimitedDataProtector _protector =
        provider.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    public string Protect(AddBookAssistantTranscript transcript) =>
        _protector.Protect(JsonSerializer.Serialize(transcript), time.GetUtcNow() + Lifetime);

    /// <summary>False for a token that was altered, has expired, or was protected
    /// under another purpose or key ring.</summary>
    public bool TryUnprotect(string token, [NotNullWhen(true)] out AddBookAssistantTranscript? transcript)
    {
        transcript = null;
        try
        {
            transcript = JsonSerializer.Deserialize<AddBookAssistantTranscript>(_protector.Unprotect(token));
            return transcript is not null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or JsonException)
        {
            return false;
        }
    }
}
