using System.Text.Json;
using HighSaber.Server.Data;

namespace HighSaber.Server.Community;

/// <summary>One line of the news in the game's main menu. Kind: event or post. Id: of the event. Times are unix seconds: a post only has At, an event Starts and Ends. Number: 1 for the first post there ever was, 0 for events. Picture: the address of the one chosen for a post, or "" for its shape.</summary>
public sealed record NewsItem(string Kind, string Id, string Title, string Text, long? At, long? Starts, long? Ends, int Maps, int Number = 0, string Picture = "");

/// <summary>The events and short posts of the owner. The file is read again for every answer, so a new post needs no restart.</summary>
public sealed class News(Events events, Store store, TimeProvider time, string file, ILogger<News> log)
{
    sealed record Post(string? Title, string? Text, DateTime At);
    const int Most = 20;

    /// <summary>The address changes with the picture, so that a headset gets the new one.</summary>
    public static string PictureOf(Made made) => made.Picture > 0 ? $"/api/made/{made.Id}/picture?v={made.Picture}" : "";

    List<Post> Posts()
    {
        if (!File.Exists(file)) return [];
        try { return JsonSerializer.Deserialize<List<Post>>(File.ReadAllText(file), JsonSerializerOptions.Web) ?? []; }
        catch (Exception e) when (e is JsonException or IOException)
        {
            log.LogWarning("The posts in {File} can't be read: {Why}", file, e.Message);
            return [];
        }
    }

    /// <summary>Events that are on or coming, then posts from the newest on, then events that are over. A post with a later time waits for it.</summary>
    public List<NewsItem> All()
    {
        var all = events.All.ToLookup(e => events.StateOf(e) == "over");
        var posts = Posts().Where(p => !string.IsNullOrWhiteSpace(p.Title)).Select(p => (Title: p.Title!, Text: p.Text ?? "", At: events.Seconds(p.At), Picture: ""))
            .Concat(store.AllMade(Made.Post).Select(m => (m.Title, m.Text, m.At, Picture: PictureOf(m)))).OrderBy(p => p.At).Select((p, i) => new NewsItem("post", "", p.Title, p.Text, p.At, null, null, 0, i + 1, p.Picture))
            .Where(p => p.At <= time.GetUtcNow().ToUnixTimeSeconds()).OrderByDescending(p => p.At);
        return [.. all[false].Select(Line).Concat(posts).Concat(all[true].Select(Line)).Take(Most)];
    }

    NewsItem Line(EventPlan plan)
    {
        var (starts, ends) = events.TimeOf(plan);
        return new("event", plan.Id, plan.Name, plan.About, null, starts, ends, events.MapsOf(plan).Count);
    }
}
