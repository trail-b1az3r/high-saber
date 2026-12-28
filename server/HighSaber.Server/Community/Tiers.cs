using HighSaber.Server.Accounts;
using HighSaber.Server.Data;

namespace HighSaber.Server.Community;

/// <summary>A player's letter, by PP, and what it opens. E is a new account with none. Staff can do everything.</summary>
public sealed class Tiers(Store store, BeatLeaderOptions accounts, IConfiguration config)
{
    /// <summary>The PP each letter starts at, from the top. Any PP at all makes a D.</summary>
    public static readonly (string Letter, double From)[] All = [("SSS", 15000), ("SS+", 13750), ("SS", 12500), ("S", 10000), ("A", 6000), ("B", 3000), ("C", 1000), ("D", double.Epsilon), ("E", 0)];
    public const string AddMaps = "D", Playlists = "D", JoinClans = "C", RequestMaps = "C", StartClan = "B";

    /// <summary>SSS also takes a place among this many best players.</summary>
    public const int SssPlaces = 115;
    public static string Of(double pp, int rank = 0) => All.First(t => pp >= t.From && (t.Letter != "SSS" || rank is > 0 and <= SssPlaces)).Letter;
    public string Of(long player) => store.Players().FirstOrDefault(p => p.Id == player) is { } p ? Of(p.Pp, p.Rank) : Of(0);

    /// <summary>Why the player can't yet, or null when they can. "Ranks:Gate" false opens everything to everyone.</summary>
    public string? Refusal(long player, string need)
    {
        if (!config.GetValue("Ranks:Gate", true) || accounts.RolesOf(player, store) is { Admin: true } or { Ranker: true } or { Manager: true }) return null;
        var needed = All.First(t => t.Letter == need);
        if ((store.Players().FirstOrDefault(p => p.Id == player)?.Pp ?? 0) >= needed.From) return null;
        return need == "D" ? "This needs rank D. Set a score with PP on a ranked map first." : $"This needs rank {need}, from {needed.From:0} PP.";
    }
}
