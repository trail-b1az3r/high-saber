using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using HighSaber.Server;
using HighSaber.Server.Data;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

public sealed class ModRequestTests
{
    static object Wish(string id = "CoolMod", string version = "1.2.3", string game = "1.40.8_7379", string download = "https://github.com/a/b/releases/download/v1.2.3/CoolMod.qmod", string? website = null) => new
    {
        name = "Cool Mod", id, version, game, download, source = "https://github.com/a/b", author = "Someone", about = "Makes the notes cool.", contact = "someone#1", website,
    };

    /// <summary>As the page at mods.mbs. sends it: as text, so that browsers don't ask first.</summary>
    static Task<HttpResponseMessage> Send(HttpClient from, object wish) => from.PostAsync("/api/mbs/requests", new StringContent(JsonSerializer.Serialize(wish), Encoding.UTF8, "text/plain"));

    static HttpClient From(App app, string address)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", address);
        return client;
    }

    static HttpClient Browser(App app, Store store, long id)
    {
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + store.AddSession(id));
        return browser;
    }

    [Fact]
    public void A_wish_needs_a_qmod_over_https_and_plain_text()
    {
        var good = new ModRequestWish(" Cool Mod ", "CoolMod", "1.2.3", "1.40.8_7379", "https://x.example/CoolMod.qmod", "https://x.example", "Ann", "Cool.", null);
        var (wish, problem) = ModRequests.Check(good);
        Assert.Null(problem);
        Assert.Equal("Cool Mod", wish!.Name);
        Assert.Equal("", wish.Contact);
        Assert.NotNull(ModRequests.Check(good with { Download = "http://x.example/CoolMod.qmod" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Download = "https://x.example/CoolMod.zip" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Download = "https://me:secret@x.example/CoolMod.qmod" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Source = "javascript:alert(1)" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Id = "cool mod" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Version = "v1" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Game = "latest" }).Problem);
        Assert.NotNull(ModRequests.Check(good with { About = new string('a', 301) }).Problem);
        Assert.NotNull(ModRequests.Check(good with { Name = "a\nb" }).Problem);
        Assert.Null(ModRequests.Check(good with { Version = "1.2.3-beta.1", Game = "1.40.8" }).Problem);
    }

    [Fact]
    public async Task Anyone_can_ask_a_few_times_a_day_and_only_admins_see_and_answer()
    {
        using var app = new App();
        foreach (string name in new[] { "Owner", "Admin", "Ann" }) await app.Headset(name);
        var store = app.Services.GetRequiredService<Store>();
        store.SetRoles(2, new(true, false));
        var stranger = From(app, "203.0.113.5");

        Assert.Equal(HttpStatusCode.BadRequest, (await Send(stranger, Wish(download: "https://x.example/CoolMod.zip"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await stranger.PostAsync("/api/mbs/requests", new StringContent("not json", Encoding.UTF8, "text/plain"))).StatusCode);
        // A program that fills in every field is told that it went, and nothing is kept
        Assert.Equal(HttpStatusCode.OK, (await Send(stranger, Wish(website: "https://spam.example"))).StatusCode);
        Assert.Equal(0, store.OpenModRequests());

        Assert.Equal(HttpStatusCode.OK, (await Send(stranger, Wish())).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(From(app, "198.51.100.7"), Wish())).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(stranger, Wish(version: "1.2.4"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(stranger, Wish(id: "OtherMod"))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Send(stranger, Wish(id: "Fourth"))).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/mbs/requests")).StatusCode);
        var ann = Browser(app, store, 3);
        Assert.Equal(HttpStatusCode.Forbidden, (await ann.GetAsync("/api/mbs/requests")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ann.PostAsJsonAsync("/api/mbs/requests/1", new { approve = true })).StatusCode);

        var admin = Browser(app, store, 2);
        var listed = await App.Json(await admin.GetAsync("/api/mbs/requests"));
        Assert.Equal(3, listed["open"]!.AsArray().Count);
        Assert.Equal("someone#1", (string?)listed["open"]![0]!["contact"]);
        Assert.Null(listed["open"]![0]!["address"]);
        // A form on another site can't answer for the admin: it can only send text
        // (routing finds no answer that takes text, and the request stays open)
        Assert.NotEqual(HttpStatusCode.OK, (await admin.PostAsync("/api/mbs/requests/1", new StringContent("{\"approve\":true}", Encoding.UTF8, "text/plain"))).StatusCode);
        Assert.Equal(3, store.OpenModRequests());

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/mbs/requests/1", new { approve = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/mbs/requests/1", new { approve = false })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/mbs/requests/3", new { approve = false })).StatusCode);

        var mods = await App.Json(await stranger.GetAsync("/api/mbs/mods"));
        var cool = mods["1.40.8_7379"]!["CoolMod"]!["1.2.3"]!;
        Assert.Equal("Cool Mod", (string?)cool["name"]);
        Assert.Equal("https://github.com/a/b/releases/download/v1.2.3/CoolMod.qmod", (string?)cool["download"]);
        Assert.Equal("Scotland2", (string?)cool["modloader"]);
        Assert.Null(mods["1.40.8_7379"]!["OtherMod"]);
        Assert.Null(mods["1.40.8_7379"]!["CoolMod"]!["1.2.4"]);

        // A declined one can be asked for again
        Assert.Equal(HttpStatusCode.OK, (await Send(From(app, "198.51.100.7"), Wish(id: "OtherMod"))).StatusCode);
        // Taken off again
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync("/api/mbs/requests/1", new { approve = false, withdraw = true })).StatusCode);
        Assert.Empty((await App.Json(await stranger.GetAsync("/api/mbs/mods"))).AsObject());
    }

    [Fact]
    public async Task The_page_at_mods_mbs_may_read_and_send_and_MBS_reads_the_approved_mods()
    {
        using var app = new App();
        app.Settings["PublicUrl"] = "https://scores.example";
        var anyone = app.CreateClient(new() { BaseAddress = new("https://scores.example"), AllowAutoRedirect = false });
        async Task<string?> Allowed(HttpRequestMessage request)
        {
            request.Headers.Add("Origin", "https://mods.mbs.scores.example");
            var response = await anyone.SendAsync(request);
            return response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? values.Single() : null;
        }
        Assert.Equal("https://mods.mbs.scores.example", await Allowed(new(HttpMethod.Get, "/api/mbs/mods")));
        Assert.Equal("https://mods.mbs.scores.example", await Allowed(new(HttpMethod.Get, "/api/downloads")));
        Assert.Equal("https://mods.mbs.scores.example", await Allowed(new(HttpMethod.Post, "/api/mbs/requests") { Content = new StringContent(JsonSerializer.Serialize(Wish()), Encoding.UTF8, "text/plain") }));
        Assert.Null(await Allowed(new(HttpMethod.Get, "/api/mbs/requests")));
        Assert.Null(await Allowed(new(HttpMethod.Get, "/api/account")));

        var other = new HttpRequestMessage(HttpMethod.Get, "/api/mbs/mods");
        other.Headers.Add("Origin", "https://evil.example");
        Assert.False((await anyone.SendAsync(other)).Headers.Contains("Access-Control-Allow-Origin"));

        // On MBS's own name, as MBS asks for it
        var mbs = new HttpRequestMessage(HttpMethod.Get, "https://mbs.scores.example/api/mbs/mods");
        var answer = await anyone.SendAsync(mbs);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("application/json", answer.Content.Headers.ContentType?.MediaType);
    }
}
