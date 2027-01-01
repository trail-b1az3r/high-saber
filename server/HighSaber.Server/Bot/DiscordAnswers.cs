using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HighSaber.Server.Accounts;
using HighSaber.Server.Community;
using HighSaber.Server.Data;
using HighSaber.Server.Maps;

namespace HighSaber.Server.Bot;

/// <summary>Answers what people type on Discord. Everybody sees what somebody who isn't signed in sees on the website: no private attempts, and nobody who is banned.</summary>
public sealed partial class DiscordAnswers(Store store, Clans clans, Events events, BatchPages batches, DiscordLogins logins, string site)
{
    const int PageSize = 8, Suggestions = 25, Ping = 1, Typed = 2, Pressed = 3, Suggesting = 4, MostFeeds = 10;
    const string Accent = "#ff3df2";
    static readonly CultureInfo English = CultureInfo.InvariantCulture;
    readonly string site = site.TrimEnd('/');

    /// <summary>Who asks and with what. Player: the HighSaber player they connected.</summary>
    sealed record Asked(string User, string Name, long? Player, JsonNode Whole, Dictionary<string, JsonNode> Options)
    {
        public string? Text(string option) => Options.GetValueOrDefault(option)?.ToString().Trim() is { Length: > 0 and <= 200 } text ? text : null;
    }
    /// <summary>A problem to tell only who asked.</summary>
    sealed class Refusal(string why) : Exception(why);

    public JsonNode Answer(JsonNode interaction)
    {
        int type = (int?)interaction["type"] ?? 0;
        if (type == Ping) return new JsonObject { ["type"] = 1 };
        var user = interaction["member"]?["user"] ?? interaction["user"];
        string id = (string?)user?["id"] ?? "";
        var options = (interaction["data"]?["options"] as JsonArray)?.Where(o => o?["name"] != null && o["value"] != null).ToDictionary(o => (string)o!["name"]!, o => o!["value"]!) ?? [];
        // A linked player that was banned for good is nobody here either
        var asked = new Asked(id, (string?)user?["global_name"] ?? (string?)user?["username"] ?? "", store.PlayerOnDiscord(id) is { } player && store.BanOf(player) is not { Until: 0 } ? player : null, interaction, options);
        try
        {
            return type switch
            {
                Suggesting => new JsonObject { ["type"] = 8, ["data"] = new JsonObject { ["choices"] = Suggest(asked) } },
                Typed => new JsonObject { ["type"] = 4, ["data"] = Reply(asked, (string?)interaction["data"]?["name"] ?? "") },
                // 7: changes the message with the button
                Pressed => new JsonObject { ["type"] = 7, ["data"] = Turn(asked, (string?)interaction["data"]?["custom_id"] ?? "") },
                _ => throw new Refusal("This isn't something the bot knows."),
            };
        }
        catch (Refusal e) { return new JsonObject { ["type"] = 4, ["data"] = Alone(e.Message) }; }
    }

    JsonObject Reply(Asked a, string command) => command switch
    {
        "rank" => Rank(Whose(a)),
        "scores" => Scores(Whose(a), a.Text("sort") ?? "pp", 1),
        "replay" => Replay(a),
        "preview" => Preview(MapOf(a.Text("map"))),
        "map" => Map(MapOf(a.Text("map"))),
        "top" => Top((a.Text("country") ?? "").ToUpperInvariant(), 1),
        "compare" => Compare(Whose(a), Named(a, a.Text("with") ?? "")),
        "clans" => AllClans(1),
        "clan" => OneClan(ClanOf(a.Text("clan")!)),
        "clanchanges" => Changes(a.Text("clan") is { } clan ? ClanOf(clan).Id : 0, 1),
        "batch" => Batch(a.Options.TryGetValue("number", out var n) && int.TryParse(n.ToString(), out int number) ? number : null, 1),
        "events" => AllEvents(),
        "login" => Login(a),
        "logout" => a.Player != null && store.UnlinkDiscord(a.Player.Value) ? Alone("Your Discord account is no longer connected to HighSaber.") : Alone("Your Discord account isn't connected to a player."),
        "feed" => Feed(a),
        "help" => Help(),
        _ => throw new Refusal("This command is gone. Discord shows the new ones after a restart of the app."),
    };

    /// <summary>The buttons below a list. Their id says what the list was, like "scores:12:pp:2".</summary>
    JsonObject Turn(Asked a, string id)
    {
        var parts = id.Split(':');
        int page = int.TryParse(parts[^1], out int at) ? Math.Clamp(at, 1, 1000) : 1;
        return (parts[0], parts.Length) switch
        {
            ("scores", 4) => Scores(Visible(a, long.TryParse(parts[1], out long player) ? player : 0), parts[2], page),
            ("top", 3) => Top(parts[1], page),
            ("clans", 2) => AllClans(page),
            ("changes", 3) => Changes(long.TryParse(parts[1], out long clan) ? clan : 0, page),
            ("batch", 3) => Batch(int.TryParse(parts[1], out int number) ? number : null, page),
            _ => throw new Refusal("This button no longer works. Type the command again."),
        };
    }

    // ---- who and what is meant ----

    Player Visible(Asked a, long id)
    {
        if (a.Player is { } me && store.HasBlocked(id, me)) throw new Refusal("This player has blocked you.");
        return store.Players().FirstOrDefault(p => p.Id == id) ?? throw new Refusal("There is no such player.");
    }

    Player Whose(Asked a)
    {
        if (a.Text("player") is { } name) return Named(a, name);
        if (a.Text("member") is { } member) return store.PlayerOnDiscord(member) is { } linked ? Visible(a, linked) : throw new Refusal("They haven't connected a HighSaber player yet. They can do it with /login.");
        return a.Player is { } me ? Visible(a, me) : throw new Refusal("Say which player, or connect yours with /login.");
    }

    Player Named(Asked a, string text)
    {
        if (text.StartsWith("player:", StringComparison.Ordinal) && long.TryParse(text.AsSpan(7), out long id)) return Visible(a, id);
        var all = store.Players();
        var found = all.FirstOrDefault(p => p.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? Matching(all, text).FirstOrDefault() ?? throw new Refusal($"No player is called {Plain(text)}.");
        return Visible(a, found.Id);
    }

    static IEnumerable<Player> Matching(List<Player> all, string text) => all.Where(p => p.Name != Store.Unknown && p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(p => !p.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ThenBy(p => p.Rank);

    Difficulty MapOf(string? text)
    {
        if (text == null) throw new Refusal("Say which map.");
        if (text.StartsWith("map:", StringComparison.Ordinal) && long.TryParse(text.AsSpan(4), out long id) && store.GetDifficulty(id) is { } chosen) return chosen;
        return store.Suggest(text, 1, 0).Maps.FirstOrDefault() ?? throw new Refusal($"No map here is called {Plain(text)}.");
    }

    Clan ClanOf(string text)
    {
        var all = clans.All();
        return (text.StartsWith("clan:", StringComparison.Ordinal) && long.TryParse(text.AsSpan(5), out long id) ? all.FirstOrDefault(c => c.Id == id) : null)
            ?? all.FirstOrDefault(c => c.Tag.Equals(text, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(c => c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)) ?? throw new Refusal($"No clan is called {Plain(text)}.");
    }

    JsonArray Suggest(Asked a)
    {
        var typing = (a.Whole["data"]?["options"] as JsonArray)?.FirstOrDefault(o => (bool?)o?["focused"] == true);
        string text = typing?["value"]?.ToString().Trim() ?? "";
        if (text.Length > 100) return [];
        IEnumerable<(string Name, string Value)> found = (string?)typing?["name"] switch
        {
            "map" => Maps(text),
            "clan" => clans.All().Where(c => c.Tag.Contains(text, StringComparison.OrdinalIgnoreCase) || c.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(c => ($"{c.Tag} {c.Name}", "clan:" + c.Id)),
            "player" or "with" => Matching(store.Players(), text).Select(p => ($"{p.Name} (#{p.Rank})", "player:" + p.Id)),
            _ => [],
        };
        return [.. found.Take(Suggestions).Select(f => new JsonObject { ["name"] = Short(f.Name, 100), ["value"] = f.Value })];

        // All difficulties once only a few songs are left, before that one of each
        IEnumerable<(string, string)> Maps(string words)
        {
            var songs = store.Suggest(words, Suggestions, 0).Maps;
            var all = songs.Count > 5 ? songs : songs.SelectMany(s => store.OtherDifficulties(s).Select(o => store.FindDifficulty(s.Hash, o.Mode, o.Difficulty)).OfType<Difficulty>().Where(d => !d.LightShow).Prepend(s).DistinctBy(d => d.Id).OrderByDescending(d => d.Stars));
            return all.Select(m => ($"{Short(m.Song.Name, 60)} ({Level(m)}{(m.HasStars ? $", {m.Stars.ToString("0.00", English)}★" : "")})", "map:" + m.Id));
        }
    }

    // ---- players ----

    JsonObject Rank(Player p)
    {
        string letter = Tiers.Of(p.Pp, p.Rank);
        int at = Array.FindIndex(Tiers.All, t => t.Letter == letter);
        string next = at <= 0 ? "" : Tiers.All[at - 1] is var above && p.Pp < above.From && above.From >= 1 ? $"{Pp(above.From - p.Pp)} until {above.Letter}" : above.Letter == "SSS" ? $"A place among the best {Tiers.SssPlaces} makes it SSS" : "The first PP makes it D";
        return Card(p.Name, "/player/" + p.Id, $"# {letter}\n**{Pp(p.Pp)}**{(next == "" ? "" : "\n" + next)}", ColorOf(p), Picture(p), [
            ("Worldwide", $"#{p.Rank}"), ("Country", p.CountryRank > 0 ? $"#{p.CountryRank} :flag_{p.Country.ToLowerInvariant()}:" : "None"), ("Best play", Pp(p.TopPp)),
            ("Accuracy", Percent(p.Accuracy)), ("Ranked plays", p.Ranked.ToString("N0", English)), ("Clans", p.Clans is { Count: > 0 } tags ? Plain(string.Join(" ", tags.Select(t => t.Tag))) : "None")],
            buttons: [Press("Scores", $"scores:{p.Id}:pp:1"), Link("Profile", "/player/" + p.Id)]);
    }

    JsonObject Scores(Player p, string sort, int page)
    {
        int skip = (page - 1) * PageSize;
        var rows = sort == "recent" ? store.RecentPlays(p.Id, PageSize + 1, skip) : Store.IsPlayOrder(sort) ? store.PlaysBy(sort, p.Id, PageSize + 1, skip) : store.TopPlays(p.Id, PageSize + 1, skip);
        if (rows.Count == 0) return Card(p.Name, "/player/" + p.Id, page > 1 ? "There are no more." : "No scores yet.", ColorOf(p), Picture(p));
        string title = sort switch { "recent" => "newest scores", "accuracy" => "most accurate scores", "stars" => "hardest maps", _ => "best scores" };
        return Card($"{p.Name}, {title}", "/player/" + p.Id, string.Join("\n", rows.Take(PageSize).Select(Line)), ColorOf(p), Picture(p), buttons: Pages($"scores:{p.Id}:{sort}", page, rows.Count > PageSize));
    }

    string Line(ScoreRow s) => $"**{Grade(s.Accuracy)}** [{Plain(Short(s.Song, 50))}]({site}/map/{Uri.EscapeDataString(s.Hash)}/{Uri.EscapeDataString(s.Mode)}/{s.Difficulty}) {Level(s.Difficulty, s.Mode)}"
        + $"\n{Percent(s.Accuracy)}{(s.Pp > 0 ? ", " + Pp(s.Pp) : "")}{(s.Modifiers == "" ? "" : ", " + Plain(s.Modifiers))}, {Mistakes(s)}{(s.Replay ? $", [replay]({site}/watch/{s.Id})" : "")}, <t:{s.SetAt}:R>";

    JsonObject Compare(Player a, Player b)
    {
        if (a.Id == b.Id) throw new Refusal("Choose two different players.");
        string Row(string what, double x, double y, Func<double, string> show, bool less = false) => $"**{what}**\n{((less ? x < y : x > y) ? "▸ " : "")}{show(x)} | {show(y)}{((less ? y < x : y > x) ? " ◂" : "")}";
        var theirs = store.TopPlays(b.Id, 5000).ToDictionary(s => s.DifficultyId);
        var both = store.TopPlays(a.Id, 5000).Where(s => theirs.ContainsKey(s.DifficultyId)).ToList();
        int ahead = both.Count(s => s.Pp > theirs[s.DifficultyId].Pp), behind = both.Count(s => s.Pp < theirs[s.DifficultyId].Pp);
        return Card($"{a.Name} and {b.Name}", "/player/" + a.Id, string.Join("\n", Row("Rank", a.Rank, b.Rank, n => $"#{n} {Tiers.Of(n == a.Rank ? a.Pp : b.Pp, (int)n)}", true), Row("PP", a.Pp, b.Pp, Pp), Row("Best play", a.TopPp, b.TopPp, Pp), Row("Accuracy", a.Accuracy, b.Accuracy, Percent), Row("Ranked plays", a.Ranked, b.Ranked, n => n.ToString("N0", English)),
            both.Count == 0 ? "They have played no ranked map in common." : $"**Maps both played**\n{Plain(a.Name)} is ahead on {ahead}, {Plain(b.Name)} on {behind}"), ColorOf(a), Picture(a));
    }

    JsonObject Top(string country, int page)
    {
        if (country != "" && !Country().IsMatch(country)) throw new Refusal("A country is two letters, like DE or US.");
        var all = store.Players().Where(p => country == "" || p.Country == country).ToList();
        if (all.Count == 0) throw new Refusal(country == "" ? "Nobody is in the ranking yet." : "Nobody from there is in the ranking yet.");
        page = Math.Min(page, (all.Count - 1) / 10 + 1);
        return Card(country == "" ? "Ranking" : $"Ranking of {country}", country == "" ? "/players" : "/players?country=" + country, string.Join("\n", all.Skip((page - 1) * 10).Take(10).Select(p =>
            $"**#{(country == "" ? p.Rank : p.CountryRank)}** [{Plain(p.Name)}]({site}/player/{p.Id}) **{Tiers.Of(p.Pp, p.Rank)}** {Pp(p.Pp)}{(country == "" && p.Country != "" ? $" :flag_{p.Country.ToLowerInvariant()}:" : "")}")), buttons: Pages("top:" + country, page, all.Count > page * 10));
    }

    // ---- maps and replays ----

    JsonObject Replay(Asked a)
    {
        var player = Whose(a);
        ScoreRow? score;
        if (a.Text("map") is { } words)
        {
            var map = MapOf(words);
            score = store.Leaderboard(map.Id).FirstOrDefault(s => s.PlayerId == player.Id) ?? throw new Refusal($"{Plain(player.Name)} has no score on {Plain(map.Song.Name)} ({Level(map)}).");
            if (!score.Replay) throw new Refusal("There is no replay of this score.");
        }
        else score = store.RecentPlays(player.Id, 50).FirstOrDefault(s => s.Replay) ?? throw new Refusal($"{Plain(player.Name)} has no replay yet.");
        // The link shows the play as a video in Discord, if the website makes one of it
        return Message($"{site}/watch/{score.Id}", [], [Link("Watch in HyperViewer", "/watch/" + score.Id), .. store.GetDifficulty(score.DifficultyId) is { } played && CanPreview(played) ? [Link("Preview map", PreviewOf(score.Hash, score.Mode, score.Difficulty))] : Array.Empty<JsonObject>(), Link("Score", "/score/" + score.Id)]);
    }

    JsonObject Preview(Difficulty m) => !CanPreview(m) ? throw new Refusal("This map can't be previewed.")
        : Card(m.Song.Name, MapPath(m), $"{About(m)}\nHyperViewer plays the map in your browser.", thumbnail: Cover(m.Song), buttons: [Link("Watch preview", PreviewOf(m.Hash, m.Mode, m.Name)), Link("Leaderboard", MapPath(m))]);

    JsonObject Map(Difficulty m)
    {
        var all = store.Leaderboard(m.Id);
        string holder = clans.OnMap(m.Id)?.Holder is { } h && clans.Find(h) is { } clan ? $"\nHeld by **{Plain(clan.Tag)}** {Plain(clan.Name)}" : "";
        return Card(m.Song.Name, MapPath(m), About(m) + holder + "\n\n" + (all.Count == 0 ? "Nobody has played this yet." : string.Join("\n", all.Take(5).Select(s =>
            $"**#{s.Rank}** [{Plain(s.PlayerName)}]({site}/player/{s.PlayerId}) {Percent(s.Accuracy)}{(s.Pp > 0 ? ", " + Pp(s.Pp) : "")}{(s.Replay ? $", [replay]({site}/watch/{s.Id})" : "")}"))), thumbnail: Cover(m.Song),
            buttons: [Link("Leaderboard", MapPath(m)), .. CanPreview(m) ? [Link("Preview map", PreviewOf(m.Hash, m.Mode, m.Name))] : Array.Empty<JsonObject>()]);
    }

    static string About(Difficulty m) => string.Join("\n", new[] { Plain(string.Join(", ", new[] { m.Song.Author, m.Song.Mapper == "" ? "" : "mapped by " + m.Song.Mapper }.Where(t => t != ""))), Level(m) + Stars(m) }.Where(t => t != ""));
    static string Stars(Difficulty m) => m.State == "ranked" ? $", **{m.Stars.ToString("0.00", English)}★**{(m.Type is { } type ? " " + type : "")}" : m.State == "rated" ? $", {m.Stars.ToString("0.00", English)}★, no PP" : ", not ranked";
    // As on the website: songs of the game only when they are known
    static bool CanPreview(Difficulty m) => !GameSongs.Is(m.Hash) || m.Song.Pack != "";
    static string PreviewOf(string hash, string mode, string difficulty) => $"/#/look/{Uri.EscapeDataString(hash)}/{Uri.EscapeDataString(mode)}/{difficulty}";
    static string MapPath(Difficulty m) => $"/map/{Uri.EscapeDataString(m.Hash)}/{Uri.EscapeDataString(m.Mode)}/{m.Name}";

    JsonObject Batch(int? number, int page)
    {
        if (batches.Find(number) is not var (batch, songs)) throw new Refusal(number == null ? $"There hasn't been a batch yet. The first one comes <t:{batches.Next}:R>." : "There is no batch with this number.");
        page = Math.Clamp(page, 1, Math.Max(1, (songs.Count - 1) / 10 + 1));
        string list = songs.Count == 0 ? "No maps were approved for it." : string.Join("\n", songs.Skip((page - 1) * 10).Take(10).Select(Song));
        return Card($"Batch #{batch.Number}, {BatchPages.NameOf(batch)}", "/discover?batch=" + batch.Number, $"{songs.Count} {(songs.Count == 1 ? "song" : "songs")}{(BatchPages.IsRated(songs) ? "" : ", still being rated")}\n\n{list}\n\nThe next batch comes <t:{batches.Next}:R>.",
            thumbnail: songs.Count > 0 ? Cover(songs[0].Song) : null, buttons: Pages("batch:" + batch.Number, page, songs.Count > page * 10));
    }

    static string Song(BatchSong s) => $"**{Plain(Short(s.Song.Name, 60))}** {string.Join(", ", s.Difficulties.Select(d => Level(d.Name, d.Mode) + (d.Map is { HasStars: true } m ? $" {m.Stars.ToString("0.00", English)}★" : "")))}";

    JsonObject AllEvents()
    {
        var open = events.All.Where(e => events.StateOf(e) != "over").Take(10).ToList();
        if (open.Count == 0) return Card("Events", "/events", "No event is on or planned right now.");
        return Card("Events", "/events", string.Join("\n\n", open.Select(e => { var (starts, ends) = events.TimeOf(e); return $"[**{Plain(e.Name)}**]({site}/event/{Uri.EscapeDataString(e.Id)})\n{(events.StateOf(e) == "soon" ? $"Starts <t:{starts}:R>" : $"Ends <t:{ends}:R>")}, {e.Maps.Count} {(e.Maps.Count == 1 ? "map" : "maps")}"; })));
    }

    // ---- clans ----

    JsonObject AllClans(int page)
    {
        var all = clans.All().OrderBy(c => c.Rank).ToList();
        if (all.Count == 0) return Card("Clans", "/clans", "There are no clans yet.");
        page = Math.Min(page, (all.Count - 1) / 10 + 1);
        return Card("Clans", "/clans", string.Join("\n", all.Skip((page - 1) * 10).Take(10).Select(c => $"**#{c.Rank}** [{Plain(c.Tag)}]({site}/clan/{c.Id}) {Plain(c.Name)}, {Pp(c.Pp)}, {c.Captured} {(c.Captured == 1 ? "map" : "maps")}")), buttons: [.. Pages("clans", page, all.Count > page * 10) ?? [], Press("What changed", "changes:0:1")]);
    }

    JsonObject OneClan(Clan c)
    {
        var members = store.Members(c.Id).ToHashSet();
        var best = store.Players().Where(p => members.Contains(p.Id)).Take(10).ToList();
        var changed = store.ClanEvents(c.Id, 5);
        return Card($"{c.Tag} {c.Name}", "/clan/" + c.Id, string.Join("\n\n", new[] { Plain(c.About), string.Join("\n", best.Select(p => $"[{Plain(p.Name)}]({site}/player/{p.Id}) **{Tiers.Of(p.Pp, p.Rank)}** {Pp(p.Pp)}{(p.Id == c.Leader ? ", leads it" : "")}")),
            changed.Count == 0 ? "" : "**What changed**\n" + string.Join("\n", changed.Select(e => Sentence(e, false))) }.Where(t => t != "")), c.Color, c.Picture > 0 ? $"{site}/api/clans/{c.Id}/picture?v={c.Picture}" : null,
            [("Place", $"#{c.Rank}"), ("PP", Pp(c.Pp)), ("Maps held", c.Captured.ToString("N0", English)), ("Players", c.Players.ToString("N0", English)), ("Accuracy", Percent(c.AverageAccuracy))], [Link("Clan", "/clan/" + c.Id), Link("Map of the clans", "/clans/map")]);
    }

    JsonObject Changes(long clan, int page)
    {
        var of = clan == 0 ? null : clans.Find(clan);
        var all = store.ClanEvents(clan, page * 10 + 1);
        string title = of == null ? "What changed among the clans" : $"What changed at {of.Tag}";
        if (all.Count == 0) return Card(title, "/clans", "Nothing has changed yet.");
        return Card(title, of == null ? "/clans" : "/clan/" + of.Id, string.Join("\n", all.Skip((page - 1) * 10).Take(10).Select(e => Sentence(e, clan == 0))) is { Length: > 0 } text ? text : "There is no more.", of?.Color ?? Accent, buttons: Pages("changes:" + clan, page, all.Count > page * 10));
    }

    static string Sentence(ClanEvent e, bool name) => $"{(name ? $"**{Plain(e.Tag)}** " : "")}{Plain(ClanNews.Say(e))}, <t:{e.At}:R>";

    /// <summary>What a channel that follows gets. Null when there is nothing new.</summary>
    public JsonObject? NewsFor(List<ClanEvent> changed) => changed.Count == 0 ? null
        : Card("What changed among the clans", "/clans", string.Join("\n", changed.Select(e => Sentence(e, true))), changed.DistinctBy(e => e.Clan).Count() == 1 ? changed[0].Color : Accent);
    public JsonObject BatchFor(int number) => Batch(number, 1);

    // ---- signing in and following ----

    JsonObject Login(Asked a)
    {
        if (a.Player is { } me) return Alone($"You are connected to **{Plain(store.NameOf(me) ?? "")}**. /logout takes that back.");
        if (a.User == "" || logins.Start(a.User, a.Name) is not { } code) throw new Refusal("Too many people are signing in right now. Try again in a few minutes.");
        var answer = Alone("Open the link, sign in to HighSaber there and confirm. It works once, for ten minutes. Don't give it to anybody.");
        answer["components"] = Row([Link("Connect my player", "/#/discord/" + code)]);
        return answer;
    }

    JsonObject Feed(Asked a)
    {
        string guild = (string?)a.Whole["guild_id"] ?? throw new Refusal("This only works in a server.");
        // Discord hides the command from everybody else, but a server can change that
        if (!Has(a.Whole["member"]?["permissions"], Commands.ManageServer)) throw new Refusal("Only somebody who may manage this server can change this.");
        string channel = a.Text("channel") ?? (string?)a.Whole["channel_id"] ?? throw new Refusal("Say which channel.");
        if (a.Options.TryGetValue("stop", out var stop) && (bool)stop) return Alone(store.Unfollow(channel, guild) ? $"Nothing more is posted in <#{channel}>." : $"Nothing was posted in <#{channel}>.");
        var rights = a.Text("channel") is { } other ? a.Whole["data"]?["resolved"]?["channels"]?[other]?["app_permissions"] : a.Whole["app_permissions"];
        if (!Has(rights, Commands.Posting)) throw new Refusal($"The bot may not post in <#{channel}>. Let it see the channel, send messages and embed links there, then try again.");
        if (store.FeedsOf(guild) >= MostFeeds && store.Feeds().All(f => f.Channel != channel)) throw new Refusal($"A server can have {MostFeeds} channels that follow. Stop one first.");
        var clan = a.Text("clan") is { } text ? ClanOf(text) : null;
        store.Follow(channel, guild, clan?.Id ?? 0, batches.All().Count);
        return Alone(clan == null ? $"Clan changes and new batches are posted in <#{channel}> from now on." : $"What changes at **{Plain(clan.Tag)}** is posted in <#{channel}> from now on.");
    }

    static bool Has(JsonNode? permissions, long needed) => long.TryParse(permissions?.ToString(), out long all) && ((all & needed) == needed || (all & 8) != 0);

    JsonObject Help() => Card("HighSaber", "/", """
        **/rank** shows a player's rank letter, PP and places
        **/scores** lists scores with their grades and replays
        **/replay** plays somebody's run, **/preview** a map nobody has to have played
        **/map** shows a map's stars, holder and best scores
        **/top** and **/compare** show how players stand
        **/clans**, **/clan** and **/clanchanges** show the clans and what changed
        **/batch** lists the maps of a month, **/events** what is on
        **/login** connects your player, so that you can leave out your name
        **/feed** posts clan changes and new batches in a channel
        """);

    // ---- how it looks ----

    static JsonObject Alone(string text) => new() { ["content"] = text, ["flags"] = 64, ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } };

    static JsonObject Message(string text, JsonArray cards, JsonObject[]? buttons) => new()
    {
        ["content"] = text, ["embeds"] = cards, ["components"] = buttons is { Length: > 0 } ? Row(buttons) : new JsonArray(),
        // A name can't call anybody
        ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
    };

    JsonObject Card(string title, string path, string text, string color = Accent, string? thumbnail = null, (string Name, string Value)[]? fields = null, JsonObject[]? buttons = null)
    {
        var card = new JsonObject { ["title"] = Short(Plain(title), 250), ["url"] = site + path, ["description"] = Short(text, 4000), ["color"] = Convert.ToInt32(color.TrimStart('#'), 16) };
        if (thumbnail != null) card["thumbnail"] = new JsonObject { ["url"] = thumbnail };
        if (fields != null) card["fields"] = new JsonArray([.. fields.Select(f => new JsonObject { ["name"] = f.Name, ["value"] = f.Value, ["inline"] = true })]);
        return Message("", [card], buttons);
    }

    static JsonArray Row(JsonObject[] buttons) => [new JsonObject { ["type"] = 1, ["components"] = new JsonArray([.. buttons]) }];
    static JsonObject Press(string label, string id, bool off = false) => new() { ["type"] = 2, ["style"] = 2, ["label"] = label, ["custom_id"] = id, ["disabled"] = off };
    JsonObject Link(string label, string path) => new() { ["type"] = 2, ["style"] = 5, ["label"] = label, ["url"] = site + path };
    /// <summary>Back and on. None when everything is on one page.</summary>
    static JsonObject[]? Pages(string of, int page, bool more) => page == 1 && !more ? null : [Press("Back", $"{of}:{page - 1}", page == 1), Press("Next", $"{of}:{page + 1}", !more)];

    static string ColorOf(Player p) => p.Look?.Color is { } color && Color().IsMatch(color) ? color : Accent;
    string? Picture(Player p) => p.Look is { Picture: > 0 } look ? $"{site}/api/players/{p.Id}/picture?v={look.Picture}" : null;
    string? Cover(SongInfo song) => song.Cover.StartsWith("https://", StringComparison.Ordinal) ? song.Cover : null;

    /// <summary>The same letters as on the website, by accuracy.</summary>
    public static string Grade(double accuracy) => accuracy switch { >= 1 => "SSS", >= .95 => "SS+", >= .9 => "SS", >= .85 => "S+", >= .8 => "S", _ => "A" };
    static string Mistakes(ScoreRow s) => s.FullCombo ? "FC" : s.Misses + s.BadCuts + s.Bombs is var n && n == 1 ? "1 mistake" : $"{n} mistakes";
    static string Pp(double pp) => pp.ToString("N2", English) + " PP";
    static string Percent(double share) => (share * 100).ToString("0.00", English) + "%";
    static string Level(Difficulty m) => Level(m.Name, m.Mode);
    static string Level(string name, string mode) => (name == "ExpertPlus" ? "Expert+" : name) + (mode == "Standard" ? "" : " " + mode);
    static string Short(string text, int most) => text.Length <= most ? text : text[..(char.IsHighSurrogate(text[most - 2]) ? most - 2 : most - 1)] + "…";
    /// <summary>Names of players, songs and clans are anybody's: they stay text and make no links, pings or headings.</summary>
    public static string Plain(string text) => Marks().Replace(text.ReplaceLineEndings(" "), @"\$0");

    [GeneratedRegex(@"[\\*_~`|<>\[\]()#:@-]")] private static partial Regex Marks();
    [GeneratedRegex("^#?[0-9a-fA-F]{6}$")] private static partial Regex Color();
    [GeneratedRegex("^[A-Z]{2}$")] private static partial Regex Country();
}
