using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace HighSaber.Server.Bot;

/// <summary>Token: of the bot, from Discord's developer portal. Without one there is no bot.</summary>
public sealed class DiscordBotOptions { public string Token { get; set; } = ""; }

public interface IDiscordApi
{
    /// <summary>Path: after /api/v10. Throws HttpRequestException when Discord can't be reached.</summary>
    Task<(int Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel);
}

public sealed class DiscordApi(IHttpClientFactory clients, DiscordBotOptions options) : IDiscordApi
{
    public async Task<(int Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken cancel)
    {
        using var http = clients.CreateClient("discord");
        using var request = new HttpRequestMessage(method, "https://discord.com/api/v10" + path);
        request.Headers.Authorization = new("Bot", options.Token.Trim());
        if (body != null) request.Content = JsonContent.Create(body);
        using var answer = await http.SendAsync(request, cancel);
        try { return ((int)answer.StatusCode, await answer.Content.ReadFromJsonAsync<JsonNode>(cancel)); }
        catch (System.Text.Json.JsonException) { return ((int)answer.StatusCode, null); }
    }
}
