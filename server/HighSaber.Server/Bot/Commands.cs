using System.Text.Json.Nodes;

namespace HighSaber.Server.Bot;

/// <summary>What people can type on Discord. Kept as Discord wants it: https://docs.discord.com/developers/interactions/application-commands</summary>
public static class Commands
{
    const int Text = 3, Flag = 5, User = 6, Channel = 7;
    /// <summary>The permission "Manage server", and those the bot needs in a channel to post there: see it, write, and show cards.</summary>
    public const long ManageServer = 32, Posting = 1024 + 2048 + 16384;

    static JsonObject Option(int type, string name, string about, bool needed = false, bool suggests = false, (string Name, string Value)[]? choices = null)
    {
        var option = new JsonObject { ["type"] = type, ["name"] = name, ["description"] = about };
        if (needed) option["required"] = true;
        if (suggests) option["autocomplete"] = true;
        if (choices != null) option["choices"] = new JsonArray([.. choices.Select(c => new JsonObject { ["name"] = c.Name, ["value"] = c.Value })]);
        if (type == Channel) option["channel_types"] = new JsonArray(0, 5);
        return option;
    }
    static JsonObject Player(string about = "Player on HighSaber. Leave it out for yourself") => Option(Text, "player", about, suggests: true);
    static JsonObject Member() => Option(User, "member", "Somebody in this server who used /login");
    static JsonObject Map(bool needed, string about = "Song name") => Option(Text, "map", about, needed, true);
    static JsonObject Clan(bool needed, string about) => Option(Text, "clan", about, needed, true);
    static JsonObject Command(string name, string about, params JsonObject[] options) => new() { ["name"] = name, ["type"] = 1, ["description"] = about, ["options"] = new JsonArray([.. options]) };

    public static JsonArray All()
    {
        var feed = Command("feed", "Post clan changes and new batches in a channel", Option(Channel, "channel", "Where to post. Leave it out for this channel"), Clan(false, "Only changes of this clan"), Option(Flag, "stop", "Stop posting there"));
        feed["default_member_permissions"] = ManageServer.ToString();
        feed["contexts"] = new JsonArray(0);
        return
        [
            Command("rank", "A player's rank letter, PP and places", Player(), Member()),
            Command("scores", "A player's scores, with their grades and replays", Player(), Member(), Option(Text, "sort", "Which ones first", choices: [("Most PP", "pp"), ("Newest", "recent"), ("Best accuracy", "accuracy"), ("Hardest", "stars")])),
            Command("replay", "Watch a replay", Player("Whose replay. Leave it out for yours"), Map(false, "On which map. Leave it out for the newest play"), Member()),
            Command("preview", "Watch a map without playing it", Map(true)),
            Command("map", "A map's stars, holder and best scores", Map(true)),
            Command("top", "The ranking", Option(Text, "country", "Two letters, like DE")),
            Command("compare", "Two players side by side", Player("One player"), Option(Text, "with", "The other player", true, true)),
            Command("clans", "The clans in order of their PP"),
            Command("clan", "A clan, its players and what changed", Clan(true, "Tag or name")),
            Command("clanchanges", "Who joined, who left and who took maps from whom", Clan(false, "Only this clan")),
            Command("batch", "The maps that were ranked together in a month", Option(4, "number", "Leave it out for the newest")),
            Command("events", "Events that are on or coming"),
            Command("login", "Connect your HighSaber player to Discord"),
            Command("logout", "Disconnect your HighSaber player from Discord"),
            feed,
            Command("help", "What this bot can do"),
        ];
    }
}
