using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace HighSaber.Server.Community;

/// <summary>Icon: a PNG, or null when the server has none.</summary>
public sealed record DiscordServer(string Name, byte[]? Icon);

public interface IDiscord
{
    /// <summary>What an invitation leads to, or null when Discord doesn't know it. Throws HttpRequestException when Discord can't be asked.</summary>
    Task<DiscordServer?> FindAsync(string invite, CancellationToken cancel);
}

public sealed partial class Discord(IHttpClientFactory clients) : IDiscord
{
    const int LargestIcon = 1024 * 1024;

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?(?:discord\.gg|discord(?:app)?\.com/invite)/([A-Za-z0-9-]{2,64})/?(?:[?#].*)?$", RegexOptions.IgnoreCase)] private static partial Regex Invite();
    [GeneratedRegex(@"^(?:https?://)?(?:[a-z0-9-]+\.)*(?:discord\.gg|discord(?:app)?\.com)(?:[/?#:]|$)", RegexOptions.IgnoreCase)] private static partial Regex OnDiscord();
    // With http:// or www., or a name with a common ending or a path. "v1.5" and "e.g." are no links
    [GeneratedRegex(@"(?:\b[a-z][a-z0-9+.-]*://|\bwww\.)\S*|(?<![\w@.-])(?:[a-z0-9-]+\.)+(?:(?:com|net|org|gg|io|co|me|tv|xyz|dev|app|link|site|online|shop|store|info|biz|club|live|fun|pro|ru|de|uk|fr|nl|eu|us|ca|au|jp|cn|be|ly|to|cc|gl|moe|lol|icu|top|vip)\b(?:[/?#:]\S*)?|[a-z]{2,}/\S*)", RegexOptions.IgnoreCase)] private static partial Regex Link();
    [GeneratedRegex(" {2,}")] private static partial Regex Spaces();

    /// <summary>The code in a link to a Discord server, or null for anything else.</summary>
    public static string? CodeOf(string? link) => link != null && Invite().Match(link.Trim()) is { Success: true } found ? found.Groups[1].Value : null;

    /// <summary>A text without its links, except those to Discord.</summary>
    public static string WithoutLinks(string text) => Spaces().Replace(Link().Replace(text, l => OnDiscord().IsMatch(l.Value) ? l.Value : ""), " ").Trim();

    sealed record Answer(Guild? Guild);
    sealed record Guild(string Id, string Name, string? Icon);

    public async Task<DiscordServer?> FindAsync(string invite, CancellationToken cancel)
    {
        using var http = clients.CreateClient("discord");
        using var answer = await http.GetAsync("https://discord.com/api/v10/invites/" + Uri.EscapeDataString(invite), cancel);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        answer.EnsureSuccessStatusCode();
        // An invitation to a group chat has no server
        if ((await answer.Content.ReadFromJsonAsync<Answer>(cancel))?.Guild is not { } guild) return null;
        byte[]? icon = null;
        if (guild.Icon != null)
        {
            try { icon = await http.GetByteArrayAsync($"https://cdn.discordapp.com/icons/{Uri.EscapeDataString(guild.Id)}/{Uri.EscapeDataString(guild.Icon)}.png?size=128", cancel); }
            catch (HttpRequestException) { }
            if (icon is null || icon.Length > LargestIcon || icon.Length < 8 || !icon.AsSpan(1).StartsWith("PNG"u8)) icon = null;
        }
        return new(guild.Name.Length > 100 ? guild.Name[..100] : guild.Name, icon);
    }
}
