using System.Globalization;
using HighSaber.Server.Data;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HighSaber.Server.Maps;
using Microsoft.AspNetCore.WebUtilities;

namespace HighSaber.Server.Accounts;

public sealed class BeatLeaderOptions
{
    /// <summary>Of an app made on BeatLeader's developer page. Without them only Steam can be used to sign in.</summary>
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    /// <summary>How many plays of a player are brought over: highest pp first, then newest.</summary>
    public int MostPlays { get; set; } = 1000;
    /// <summary>How many of the first players get a badge and their BeatLeader picture. The owner doesn't count.</summary>
    public int FirstPlayers { get; set; } = 1500;
    /// <summary>The HighSaber player whose server this is: normally the first one.</summary>
    public long Owner { get; set; } = 1;

    // Players are numbered in the order they came and are never deleted
    public bool IsFirst(long player) => player == Owner || (player > Owner ? player - 1 : player) <= FirstPlayers;

    /// <summary>What a player may do on this server. The owner may do everything.</summary>
    public Roles RolesOf(long player, Store store) => player == Owner ? new(true, true, true) : store.RolesOf(player);

    /// <summary>From then on every map needs a request, also those of the owner and rank admins. Null: not planned.</summary>
    public DateTimeOffset? LaunchedFrom { get; set; }
    public bool Launched => LaunchedFrom <= DateTimeOffset.UtcNow;

    /// <summary>Whether a map this player opens, plays or brings over is ranked without a request.</summary>
    public bool RanksAtOnce(long player, Store store) => !Launched && RolesOf(player, store).Ranker;

    /// <summary>Admins kick and ban players, only the owner also other admins.</summary>
    public bool MayBan(long admin, long player, Store store) => RolesOf(admin, store).Admin && player != Owner && player != admin && (admin == Owner || !RolesOf(player, store).Admin);

    public Badge? BadgeOf(long player) => player == 8 ? new("pcvr", "Helped make PCVR Mod possible!") : player == Owner ? new("owner", "HighSaber's owner") : IsFirst(player) ? new("first", string.Create(CultureInfo.InvariantCulture, $"One of the first {FirstPlayers:N0} players")) : null;
}

/// <summary>Why signing in didn't work. The website has a sentence for each.</summary>
public sealed class SignInException(string problem, string detail) : Exception(detail) { public string Problem => problem; }

/// <summary>Asks Steam or BeatLeader who somebody is.</summary>
public sealed partial class SignIn(BeatLeaderOptions beatLeader, IHttpClientFactory clients)
{
    public const string Steam = "steam", BeatLeader = "beatleader";
    const string SteamAddress = "https://steamcommunity.com/openid/login", OpenId = "http://specs.openid.net/auth/2.0";

    [GeneratedRegex(@"\Ahttps://steamcommunity\.com/openid/id/(7656119[0-9]{10})\z")] private static partial Regex SteamId();

    public bool Has(string provider) => provider == Steam || provider == BeatLeader && beatLeader is { ClientId.Length: > 0, ClientSecret.Length: > 0 };

    /// <summary>The provider's page. State ties the answer to the browser that asked.</summary>
    public string Address(string provider, string origin, string state) => provider == Steam
        ? QueryHelpers.AddQueryString(SteamAddress, new Dictionary<string, string?>
        {
            ["openid.ns"] = OpenId, ["openid.mode"] = "checkid_setup", ["openid.return_to"] = Back(Steam, origin) + "?state=" + state, ["openid.realm"] = origin,
            ["openid.identity"] = OpenId + "/identifier_select", ["openid.claimed_id"] = OpenId + "/identifier_select",
        })
        : QueryHelpers.AddQueryString("https://api.beatleader.com/oauth2/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = beatLeader.ClientId, ["response_type"] = "code", ["scope"] = "profile", ["redirect_uri"] = Back(BeatLeader, origin), ["state"] = state,
        });

    public static string Back(string provider, string origin) => $"{origin}/auth/{provider}/callback";

    /// <summary>Checks the provider's answer. The caller has checked the state.</summary>
    public async Task<string> WhoAsync(string provider, IQueryCollection query, string origin, string state, CancellationToken cancel)
    {
        try { return provider == Steam ? await SteamAsync(query, origin, state, cancel) : await BeatLeaderAsync(query, origin, cancel); }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !cancel.IsCancellationRequested) { throw new SignInException("unreachable", e.Message); }
    }

    async Task<string> SteamAsync(IQueryCollection query, string origin, string state, CancellationToken cancel)
    {
        // A value given twice could be read differently here and at Steam
        string Get(string name) => query["openid." + name] is { Count: 1 } value ? value.ToString() : "";
        if (Get("mode") == "cancel") throw new SignInException("cancelled", "Cancelled at Steam");
        var signed = Get("signed").Split(',');
        if (Get("mode") != "id_res" || Get("ns") != OpenId || Get("op_endpoint") != SteamAddress || Get("return_to") != Back(Steam, origin) + "?state=" + state || Get("identity") != Get("claimed_id")
            || new[] { "op_endpoint", "claimed_id", "identity", "return_to", "response_nonce" }.Except(signed).Any() || SteamId().Match(Get("claimed_id")) is not { Success: true } id)
            throw new SignInException("refused", "Steam's answer isn't for this sign-in");
        // Only Steam can say whether the signature is its own. It says yes once
        var check = query.Where(q => q.Key.StartsWith("openid.", StringComparison.Ordinal) && q.Value.Count == 1).ToDictionary(q => q.Key, q => q.Value.ToString());
        check["openid.mode"] = "check_authentication";
        using var http = clients.CreateClient("accounts");
        using var response = await http.PostAsync(SteamAddress, new FormUrlEncodedContent(check), cancel);
        response.EnsureSuccessStatusCode();
        if (!(await response.Content.ReadAsStringAsync(cancel)).Split('\n').Contains("is_valid:true")) throw new SignInException("refused", "Steam doesn't confirm the answer");
        return id.Groups[1].Value;
    }

    async Task<string> BeatLeaderAsync(IQueryCollection query, string origin, CancellationToken cancel)
    {
        if (query["error"].ToString() is { Length: > 0 } error) throw new SignInException(error == "access_denied" ? "cancelled" : "refused", "BeatLeader answered " + error);
        using var http = clients.CreateClient("accounts");
        using var given = await http.PostAsync("https://api.beatleader.com/oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = query["code"].ToString(), ["redirect_uri"] = Back(BeatLeader, origin),
            ["client_id"] = beatLeader.ClientId, ["client_secret"] = beatLeader.ClientSecret,
        }), cancel);
        if ((int)given.StatusCode is 400 or 401) throw new SignInException("refused", $"BeatLeader refused the code ({(int)given.StatusCode}). Check ClientId, ClientSecret and the app's redirect address");
        given.EnsureSuccessStatusCode();
        string? token = JsonNode.Parse(await given.Content.ReadAsStringAsync(cancel))?["access_token"].Text();
        // The token isn't kept: everything else HighSaber reads is public
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.beatleader.com/oauth2/identity") { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) } };
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel))?["id"].Text() is { Length: > 0 and < 40 } id && id.All(char.IsAsciiLetterOrDigit) ? id : throw new SignInException("refused", "BeatLeader didn't say who it is");
    }

    public static string NewState() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>
    /// This server's address as the browser sees it, or null when it isn't sure. Another website could collect Steam's answers for its own
    /// name and hand them in here, so a name only counts when the owner has set it (PublicUrl) or when it can't belong to anyone else.
    /// </summary>
    public static string? Origin(HttpContext context, string publicUrl)
    {
        var host = context.Request.Host;
        if (publicUrl.Length > 0 && Uri.TryCreate(publicUrl, UriKind.Absolute, out var known) && string.Equals(host.Value, known.Authority, StringComparison.OrdinalIgnoreCase)) return known.GetLeftPart(UriPartial.Authority);
        bool here = host.Host == "localhost" || IPAddress.TryParse(host.Host.Trim('[', ']'), out var address) && (IPAddress.IsLoopback(address) || address.Equals(Plain(context.Connection.LocalIpAddress)));
        return here ? "http://" + host.Value : null;
    }

    static IPAddress? Plain(IPAddress? address) => address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}
