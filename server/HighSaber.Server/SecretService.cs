using System.Security.Cryptography;
using System.Text;
using HighSaber.Server.Data;

namespace HighSaber.Server;

/// <summary>
/// The secret a player types into the mod to link a headset. It is worked out from a key in the data folder each time it is shown,
/// so the database alone doesn't give anybody's secret away. It can't open a player's account on the website.
/// </summary>
public sealed class SecretService(Store store, string keyFile, TimeProvider time)
{
    // No letters that look like others, as in the codes
    const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    const int Length = 12, MostWrong = 300;

    readonly Lock gate = new();
    readonly Lazy<byte[]> key = new(() => LoadKey(keyFile));
    long minute;
    int wrong;

    static byte[] LoadKey(string file)
    {
        if (File.Exists(file) && File.ReadAllBytes(file) is { Length: 32 } known) return known;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        byte[] made = RandomNumberGenerator.GetBytes(32);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var stream = new FileStream(file, options);
        stream.Write(made);
        return made;
    }

    byte[] Sign(string text) => HMACSHA256.HashData(key.Value, Encoding.UTF8.GetBytes(text));
    string Mark(string plain) => Convert.ToHexString(Sign("find:" + plain));

    string Make(long player, int version)
    {
        var secret = new StringBuilder();
        for (int round = 0; secret.Length < Length; round++)
            // Only bytes below 248 = 8 × 31, so that every letter is as likely
            foreach (byte b in Sign($"secret:{player}:{version}:{round}"))
                if (b < 248 && secret.Length < Length) secret.Append(Letters[b % Letters.Length]);
        return secret.ToString();
    }

    static string Show(string plain) => $"{plain[..4]}-{plain[4..8]}-{plain[8..]}";

    public string Of(long player)
    {
        lock (gate)
        {
            int version = store.SecretVersion(player) ?? 1;
            string plain = Make(player, version);
            // Also when the key file was lost and made anew
            store.SetSecret(player, version, Mark(plain));
            return Show(plain);
        }
    }

    /// <summary>A new secret. Headsets that were linked with the old one have to be linked again.</summary>
    public string Renew(long player)
    {
        lock (gate)
        {
            int version = (store.SecretVersion(player) ?? 0) + 1;
            string plain = Make(player, version);
            store.SetSecret(player, version, Mark(plain));
            store.DropSecretTokens(player);
            return Show(plain);
        }
    }

    /// <summary>A key for a headset. Busy: too many wrong secrets came in this minute.</summary>
    public (string? Token, string? Name, bool Busy) Link(string? typed)
    {
        string plain = string.Concat((typed ?? "").Where(char.IsAsciiLetterOrDigit).Take(Length + 1)).ToUpperInvariant();
        lock (gate)
        {
            long now = time.GetUtcNow().ToUnixTimeSeconds() / 60;
            if (now != minute) (minute, wrong) = (now, 0);
            if (wrong >= MostWrong) return (null, null, true);
            if (plain.Length != Length || store.PlayerOfSecret(Mark(plain)) is not { } player) { wrong++; return (null, null, false); }
            return (store.AddSecretToken(player), store.NameOf(player), false);
        }
    }
}
