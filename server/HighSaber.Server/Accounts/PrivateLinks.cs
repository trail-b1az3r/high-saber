using System.Text.Json;

namespace HighSaber.Server.Accounts;

/// <param name="Players">Who sees it besides the owner. Roles don't count: an admin only sees it when they are in here.</param>
public sealed record PrivateLink(string Text, string Address, long[] Players);

/// <summary>Buttons on the account page that only the owner of the server sees, and the players they chose one by one.</summary>
public sealed class PrivateLinks(string file, BeatLeaderOptions accounts)
{
    const int Most = 10, MostPlayers = 200, LongestText = 40, LongestAddress = 300;
    readonly Lock writing = new();

    public PrivateLink[] All()
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<PrivateLink[]>(File.ReadAllBytes(file), JsonSerializerOptions.Web) ?? [] : []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Those that this player sees, without who else does.</summary>
    public IEnumerable<object> For(long player) => All().Where(l => player == accounts.Owner || l.Players?.Contains(player) == true).Select(l => new { l.Text, l.Address });

    /// <summary>What is wrong with them, or null when they were saved.</summary>
    public string? Save(PrivateLink[] links)
    {
        if (links.Length > Most) return $"There can be {Most} links at most.";
        foreach (var link in links)
        {
            if (string.IsNullOrWhiteSpace(link.Text) || link.Text.Length > LongestText) return $"A link needs a text of up to {LongestText} letters.";
            if (link.Address is not { Length: <= LongestAddress } || !Uri.TryCreate(link.Address, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps) return "A link needs an address that begins with https://.";
            if (link.Players is not { Length: <= MostPlayers }) return $"A link can be for {MostPlayers} players at most.";
        }
        lock (writing)
        {
            File.WriteAllBytes(file + ".tmp", JsonSerializer.SerializeToUtf8Bytes(links.Select(l => l with { Text = l.Text.Trim(), Players = [.. l.Players.Distinct()] }), JsonSerializerOptions.Web));
            File.Move(file + ".tmp", file, true);
        }
        return null;
    }
}
