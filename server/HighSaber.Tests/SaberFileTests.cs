using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using Microsoft.Extensions.DependencyInjection;

namespace HighSaber.Tests;

public sealed class SaberFileTests
{
    const string Blade = """{"ModuleId":"reezonate.blur-saber","Version":1,"Config":{"Enabled":true,"MeshSettings":{"zOffsetTo":1,"radius":0.02}},"Children":[]}""";
    static string Preset(int? type = null) => $$"""{"ModVersion":"0.4.0","Version":1,{{(type == null ? "" : $"\"RootSettings\":{{\"Type\":{type}}},")}}"Modules":[{{Blade}}]}""";

    static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true)) foreach (var (name, text) in files) { using var to = new StreamWriter(zip.CreateEntry(name).Open()); to.Write(text); }
        return bytes.ToArray();
    }
    static Dictionary<string, string> Unzip(byte[] file)
    {
        using var zip = new ZipArchive(new MemoryStream(file));
        return zip.Entries.ToDictionary(e => e.FullName, e => { using var from = new StreamReader(e.Open()); return from.ReadToEnd(); });
    }

    [Fact]
    public async Task The_viewer_gets_the_presets_of_a_recording_as_files()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        string look = $$"""{"left":{"name":"Mine","preset":{{Preset()}},"models":{"a.obj":"diAx","../b.obj":"diAx","c.obj":"no base64!"} },"right":null,"notes":{"name":"Blocks","preset":{{Preset(7)}} } }""";
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay(), sabers: look)))))["id"]!;
        var list = (await App.Json(await ann.GetAsync($"/api/scores/{id}/reesabers"))).AsArray();
        Assert.Equal(["Mine left", "Blocks "], list.Select(p => $"{p!["name"]} {string.Join('+', p["hands"]!.AsArray())}"));
        var file = Unzip(await ann.GetByteArrayAsync((string)list[0]!["file"]!));
        Assert.Equal(["geometry/a.obj", "preset.json"], file.Keys.Order());
        Assert.Equal("v 1", file["geometry/a.obj"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Preset()), JsonNode.Parse(file["preset.json"])));
        foreach (string wrong in new[] { "right", "bombs", "sabers", "..%2F1" }) Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{id}/reesabers/{wrong}.reesaber")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync("/api/scores/999/reesabers")).StatusCode);
    }

    [Fact]
    public async Task A_player_adds_presets_for_replays_without_any()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(1));
        Task<HttpResponseMessage> Put(string name, byte[] file) => browser.PutAsync("/api/account/reesabers?name=" + Uri.EscapeDataString(name), new ByteArrayContent(file));
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PutAsync("/api/account/reesabers?name=a", new ByteArrayContent(Zip()))).StatusCode);
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())))))["id"]!;
        Assert.Empty((await App.Json(await browser.GetAsync($"/api/scores/{id}/reesabers"))).AsArray());
        foreach (byte[] wrong in new[] { [], "PK no zip"u8.ToArray(), "{}"u8.ToArray(), "<b>"u8.ToArray(), Zip(("other.json", Preset())), Encoding.UTF8.GetBytes(Preset(4)) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Put("x.reesaber", wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put("x", new byte[8 * 1024 * 1024 + 1])).StatusCode);

        byte[] mine = Zip(("preset.json", "\uFEFF" + Preset(0)), ("textures/a.png", "picture"), ("geometry/a.obj", "v 1"));
        await Put("old one.json", Encoding.UTF8.GetBytes(Preset()));
        await Put("../../SY <Prismatic>.reesaber", mine);
        var kept = await App.Json(await Put("Bomb.reesaber", Zip(("preset.json", $$"""{"Roots":[{"Type":12,"Modules":[{{Blade}}]}]}"""))));
        Assert.Equal("""{"sabers":"SY Prismatic","bombs":"Bomb"}""", kept.ToJsonString());

        var list = (await App.Json(await browser.GetAsync($"/api/scores/{id}/reesabers"))).AsArray();
        Assert.Equal(["SY Prismatic left+right", "Bomb "], list.Select(p => $"{p!["name"]} {string.Join('+', p["hands"]!.AsArray())}"));
        Assert.Equal(mine, await browser.GetByteArrayAsync((string)list[0]!["file"]!));
        var drawn = (await App.Json(await browser.GetAsync($"/api/scores/{id}/scene")))["sabers"]!;
        Assert.Equal("blade", (string?)drawn["right"]![0]!["kind"]);
        Assert.NotNull(drawn["notes"]!["bomb"]);

        Assert.Equal("""{"bombs":"Bomb"}""", (await App.Json(await browser.DeleteAsync("/api/account/reesabers/sabers"))).ToJsonString());
    }
}
