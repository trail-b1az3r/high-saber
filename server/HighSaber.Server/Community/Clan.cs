using System.Text;
using System.Text.RegularExpressions;
using HighSaber.Server.Accounts;
using HighSaber.Server.Data;

namespace HighSaber.Server.Community;

/// <summary>What stands next to a player's name.</summary>
public sealed record ClanTag(long Id, string Tag, string Color);

/// <summary>Captured: ranked difficulties on which this clan's scores are worth most. Picture counts up like a player's. Outline: a frame in the clan's colour around it.</summary>
public sealed record Clan(long Id, string Tag, string Name, string Color, string About, long Leader, string LeaderName, long Created, long Picture, int Players, double Pp, int Rank, int Captured, double AverageAccuracy, bool Outline = true, ClanDiscord? Discord = null);

/// <summary>Invite: what follows discord.gg/. At: when Discord was asked, in seconds. It also tells browsers when the icon is a new one.</summary>
public sealed record ClanDiscord(string Invite, string Name, long At, bool HasIcon);

public sealed record ClanScore(long Clan, long Difficulty, long Player, double Pp);

/// <summary>Holder: the clan in front, or null when two are even.</summary>
public sealed record ClanStanding(long Clan, double Pp, int Players);
public sealed record MapStanding(long Difficulty, long? Holder, List<ClanStanding> Clans);

public sealed record ClanChange(string? Tag = null, string? Name = null, string? Color = null, string? About = null, bool? Outline = null, string? Discord = null);

/// <summary>Players who compete together. As on BeatLeader, each ranked map belongs to the clan whose members' scores on it are worth most.</summary>
public sealed partial class Clans(Store store, Profiles profiles, IDiscord discord, TimeProvider time, ILogger<Clans> log)
{
    /// <summary>A player can be in four, and have started one of them. Their scores count for each. The All Seeing Eye doesn't count.</summary>
    public const int MostPerPlayer = 4, LongestName = 25, LongestAbout = 300;
    /// <summary>Each score of a clan on a map counts this much of the one above it.</summary>
    public const double MapWeight = 0.8;
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20), IconFresh = TimeSpan.FromMinutes(10);

    [GeneratedRegex(@"^[A-Z0-9_\-&$]{2,4}\z")] private static partial Regex Tag();
    /// <summary>Letters, their marks and digits of any language, single spaces, and four signs.</summary>
    [GeneratedRegex(@"^[\p{L}\p{M}\p{N}_\-&$]+( [\p{L}\p{M}\p{N}_\-&$]+)*\z")] private static partial Regex Name();
    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}]")] private static partial Regex NotLetters();
    [GeneratedRegex("^#[0-9a-f]{6}$")] private static partial Regex Color();

    /// <summary>Two names with the same key are the same to players: capitals, spaces, signs and wide letters make no difference.</summary>
    static string KeyOf(string name) => NotLetters().Replace(name.Normalize(NormalizationForm.FormKC), "").ToLowerInvariant();

    readonly Lock reading = new(), naming = new();
    (DateTimeOffset At, List<Clan> Clans, Dictionary<long, MapStanding> Maps)? known;

    /// <summary>Who holds what. The best score of each member counts, on ranked maps only.</summary>
    public static Dictionary<long, MapStanding> Standings(IEnumerable<ClanScore> scores) => scores.GroupBy(s => s.Difficulty).ToDictionary(m => m.Key, m =>
    {
        var byClan = m.GroupBy(s => s.Clan).ToList();
        var memberships = m.GroupBy(s => s.Player).ToDictionary(g => g.Key, g => g.Select(s => s.Clan).Distinct().ToHashSet());
        double Weighted(IEnumerable<ClanScore> scores) => scores.Select(s => s.Pp).OrderDescending().Select((p, i) => p * Math.Pow(MapWeight, i)).Sum();
        var clans = byClan.Select(c => new ClanStanding(c.Key, Math.Round(Weighted(c), 4), c.Count()))
            .OrderByDescending(c => c.Pp).ThenBy(c => c.Clan).ToList();
        long? holder = clans[0].Clan;
        if (clans.Count > 1 && clans[0].Pp == clans[1].Pp)
        {
            // A player in several clans must not make those clans appear to be competing
            // against one another with the very same score. Compare only contributions
            // from players who belong to exactly one clan when the totals are tied.
            var tied = clans.TakeWhile(c => c.Pp == clans[0].Pp).ToList();
            var exclusive = tied.Select(c => (c.Clan, Pp: Math.Round(Weighted(byClan.Single(g => g.Key == c.Clan)
                .Where(s => memberships[s.Player].Count == 1)), 4))).OrderByDescending(c => c.Pp).ThenBy(c => c.Clan).ToList();
            if (exclusive.Count > 1 && exclusive[0].Pp > exclusive[1].Pp)
                holder = exclusive[0].Clan;
            else if (tied.All(c => byClan.Single(g => g.Key == c.Clan).Select(s => s.Player).OrderBy(id => id).SequenceEqual(
                         byClan.Single(g => g.Key == tied[0].Clan).Select(s => s.Player).OrderBy(id => id))))
                holder = tied[0].Clan; // Identical contributors are one shared claim, not a contest.
            else
                holder = null;
        }
        return new MapStanding(m.Key, holder, clans);
    });

    (List<Clan> Clans, Dictionary<long, MapStanding> Maps) Read()
    {
        lock (reading)
        {
            var now = time.GetUtcNow();
            if (known is { } old && now - old.At < Fresh) return (old.Clans, old.Maps);
            var maps = Standings(store.ClanScores());
            var held = maps.Values.Where(m => m.Holder != null).CountBy(m => m.Holder!.Value).ToDictionary();
            var clans = store.Clans().Select(c => c with { Captured = held.GetValueOrDefault(c.Id), About = Discord.WithoutLinks(c.About) }).OrderByDescending(c => c.Pp).ThenBy(c => c.Id).Select((c, i) => c with { Rank = i + 1 }).ToList();
            known = (now, clans, maps);
            return (clans, maps);
        }
    }

    public void Forget() { lock (reading) known = null; }

    public List<Clan> All() => Read().Clans;
    public Clan? Find(long id) => All().FirstOrDefault(c => c.Id == id);
    public Dictionary<long, MapStanding> Maps() => Read().Maps;
    public MapStanding? OnMap(long difficulty) => Read().Maps.GetValueOrDefault(difficulty);

    /// <summary>One clan of one's own: none while leading one, or while one they started is still there.</summary>
    string? AlreadyHas(long player) => store.LedBy(player) != null ? "You already lead a clan." : store.HasFounded(player) ? "The clan you started is still there. You can start only one." : null;

    static (int, string) No(int status, string problem) => (status, problem);

    string? Wrong(ClanChange c)
    {
        if (c.Tag != null && !Tag().IsMatch(c.Tag)) return "A tag has 2 to 4 letters or digits. Of other characters, only _ - & and $ are allowed.";
        if (c.Tag != null && KeyOf(c.Tag) == "" || c.Name != null && KeyOf(c.Name) == "") return "Use at least one letter or digit.";
        if (c.Name != null && (c.Name.Length is < 2 or > LongestName || !Profiles.IsPlain(c.Name))) return $"Choose a name of 2 to {LongestName} characters.";
        if (c.Name != null && !Name().IsMatch(c.Name)) return "A name has letters, digits and spaces. Of other characters, only _ - & and $ are allowed.";
        if (c.Color != null && !Color().IsMatch(c.Color)) return "Choose a colour such as #ff1fff.";
        return c.About != null && (c.About.Length > LongestAbout || !Profiles.IsPlain(c.About.Replace("\u200d", ""))) ? $"Keep the text to {LongestAbout} characters." : null;
    }

    static ClanChange Clean(ClanChange c) => new(c.Tag?.Trim().ToUpperInvariant(), c.Name?.Trim(), c.Color?.ToLowerInvariant(), c.About == null ? null : Discord.WithoutLinks(string.Join(' ', c.About.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))), c.Outline, c.Discord);

    string? Taken(ClanChange c, long self = 0) => c.Tag != null && KeyOf(c.Tag) == KeyOf(Eyes.Tag) || c.Name != null && KeyOf(c.Name) == KeyOf(Eyes.Name) ? $"{Eyes.Name} ({Eyes.Tag}) is taken." : store.ClanNames().FirstOrDefault(o => o.Id != self && (c.Tag != null && KeyOf(o.Tag) == KeyOf(c.Tag) || c.Name != null && KeyOf(o.Name) == KeyOf(c.Name))) is { Id: > 0 } other
        ? $"Too close to the clan {other.Name} ({other.Tag}). Capitals, spaces and signs alone don't make a tag or name different." : null;

    /// <summary>Asks Discord about the link in a change. Links to anything else are dropped, as if there was none.</summary>
    async Task<(int Status, string? Problem, Action<long>? Save)> DiscordOf(string? link, ClanDiscord? now, CancellationToken cancel)
    {
        if (link == null) return (200, null, null);
        if (Discord.CodeOf(link) is not { } invite) return (200, null, clan => store.SetClanDiscord(clan, null, null));
        bool same = invite == now?.Invite;
        if (same && time.GetUtcNow().ToUnixTimeSeconds() - now!.At < IconFresh.TotalSeconds) return (200, null, null);
        try
        {
            return await discord.FindAsync(invite, cancel) is { } server ? (200, null, clan => store.SetClanDiscord(clan, invite, server)) : (400, "Discord doesn't know this invite. Make one that never expires.", null);
        }
        catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException || error is OperationCanceledException && !cancel.IsCancellationRequested)
        {
            log.LogWarning("Discord could not be asked: {Error}", error.Message);
            return same ? (200, null, null) : (503, "Discord doesn't answer. Try again in a few minutes.", null);
        }
    }

    public async Task<(long Id, int Status, string? Problem)> MakeAsync(long player, ClanChange wish, CancellationToken cancel = default)
    {
        // Nobody can make the server ask Discord without a clan to show for it
        if (AlreadyHas(player) is { } has) return (0, 409, has);
        var (status, problem, save) = await DiscordOf(wish.Discord, null, cancel);
        if (problem != null) return (0, status, problem);
        var made = Make(player, wish);
        if (made.Problem == null && save != null) { save(made.Id); Forget(); }
        return made;
    }

    public async Task<(int Status, string? Problem)> ChangeAsync(long clan, ClanChange change, CancellationToken cancel = default)
    {
        var (status, problem, save) = await DiscordOf(change.Discord, Find(clan)?.Discord, cancel);
        if (problem != null) return (status, problem);
        var changed = Change(clan, change);
        if (changed.Problem == null && save != null) { save(clan); Forget(); }
        return changed;
    }

    (long Id, int Status, string? Problem) Make(long player, ClanChange wish)
    {
        wish = Clean(wish);
        wish = wish with { Tag = wish.Tag ?? "", Name = wish.Name ?? "", Color = wish.Color ?? "", About = wish.About ?? "" };
        if (Wrong(wish) is { } wrong) return (0, 400, wrong);
        if (AlreadyHas(player) is { } has) return (0, 409, has);
        if (store.ClansOf(player).Count >= MostPerPlayer) return (0, 409, $"You are in {MostPerPlayer} clans already. Leave one first.");
        long id;
        lock (naming)
        {
            if (Taken(wish) is { } taken) return (0, 409, taken);
            if (store.AddClan(player, wish.Tag!, wish.Name!, wish.Color!, wish.About!) is not { } made) return (0, 409, "Another clan already has this tag or name.");
            id = made;
        }
        Forget();
        log.LogInformation("Player {Player} made clan {Clan}", player, id);
        return (id, 200, null);
    }

    (int Status, string? Problem) Change(long clan, ClanChange change)
    {
        change = Clean(change);
        lock (naming)
        {
            // What a clan was called before these rules stays allowed until it is changed
            var now = store.ClanNames().FirstOrDefault(c => c.Id == clan);
            change = change with { Tag = change.Tag == now.Tag ? null : change.Tag, Name = change.Name == now.Name ? null : change.Name };
            if (Wrong(change) is { } wrong) return (400, wrong);
            if (change.Tag != null && KeyOf(change.Tag) != KeyOf(now.Tag) || change.Name != null && KeyOf(change.Name) != KeyOf(now.Name)) return (409, "Letters and digits stay as the clan was started. Only capitals, spaces and _ - & $ can change.");
            if (Taken(change, clan) is { } taken) return (409, taken);
            if (!store.ChangeClan(clan, change)) return (409, "Another clan already has this tag or name.");
        }
        Forget();
        return (200, null);
    }

    public void Delete(long clan)
    {
        profiles.RemoveClanPicture(clan);
        store.DeleteClan(clan);
        Forget();
        log.LogInformation("Clan {Clan} is gone", clan);
    }

    public string? SetPicture(long clan, byte[] jpeg)
    {
        var wrong = profiles.SetClanPicture(clan, jpeg);
        Forget();
        return wrong;
    }

    /// <summary>A player asks to join, or takes an invitation.</summary>
    public (int Status, string? Problem) Join(long clan, long player)
    {
        if (store.Members(clan).Contains(player)) return No(409, "You are already in this clan.");
        if (store.ClansOf(player).Count >= MostPerPlayer) return No(409, $"You are in {MostPerPlayer} clans already. Leave one first.");
        if (store.WaitOf(clan, player) != true) { store.SetWait(clan, player, invited: false); return (200, null); }
        store.AddMember(clan, player);
        Forget();
        return (200, null);
    }

    /// <summary>The leader invites a player, or lets one in who asked.</summary>
    public (int Status, string? Problem) Invite(long clan, long player)
    {
        if (store.NameOf(player) == null) return No(404, "There is no such player.");
        if (store.Members(clan).Contains(player)) return No(409, "This player is already in the clan.");
        if (store.WaitOf(clan, player) != false) { store.SetWait(clan, player, invited: true); return (200, null); }
        if (store.ClansOf(player).Count >= MostPerPlayer) return No(409, $"This player is in {MostPerPlayer} clans already.");
        store.AddMember(clan, player);
        Forget();
        return (200, null);
    }

    /// <summary>Out of the clan, or the invitation or question is off.</summary>
    public (int Status, string? Problem) Remove(long clan, long player)
    {
        if (Find(clan)?.Leader == player) return No(409, "The leader can't leave. Hand the clan over or delete it.");
        store.RemoveMember(clan, player);
        Forget();
        return (200, null);
    }

    public (int Status, string? Problem) HandOver(long clan, long player)
    {
        if (!store.Members(clan).Contains(player)) return No(404, "This player isn't in the clan.");
        if (store.LedBy(player) != null) return No(409, "This player already leads a clan.");
        store.SetLeader(clan, player);
        Forget();
        return (200, null);
    }
}
