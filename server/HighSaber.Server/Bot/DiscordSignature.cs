using System.Text;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace HighSaber.Server.Bot;

/// <summary>Whether a request comes from Discord, which signs the time and the body of each. .NET has no Ed25519 of its own.</summary>
public static class DiscordSignature
{
    static readonly TimeSpan Oldest = TimeSpan.FromMinutes(5);

    public static bool Fits(string key, string? signature, string? timestamp, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        if (Bytes(key, Ed25519.PublicKeySize) is not { } open || Bytes(signature, Ed25519.SignatureSize) is not { } signed) return false;
        // A request somebody kept can't be sent again later
        if (timestamp is not { Length: > 0 and < 20 } || !long.TryParse(timestamp, out long at) || Math.Abs(now.ToUnixTimeSeconds() - at) > Oldest.TotalSeconds) return false;
        byte[] message = [.. Encoding.UTF8.GetBytes(timestamp), .. body];
        return Ed25519.Verify(signed, 0, open, 0, message, 0, message.Length);
    }

    static byte[]? Bytes(string? hex, int length)
    {
        if (hex?.Length != 2 * length) return null;
        try { return Convert.FromHexString(hex); }
        catch (FormatException) { return null; }
    }
}
