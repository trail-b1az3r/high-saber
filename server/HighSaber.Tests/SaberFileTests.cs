using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Data;
using HighSaber.Server.Scores;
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
    public async Task A_player_adds_an_avatar_from_pc_or_quest()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(1));
        Task<HttpResponseMessage> Put(string name, byte[] file) => browser.PutAsync("/api/account/avatars?name=" + Uri.EscapeDataString(name), new ByteArrayContent(file));
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())))))["id"]!;
        async Task<string?> Stamp() => (string?)(await App.Json(await ann.GetAsync($"/api/scores/{id}/scene")))["avatar"];
        Assert.Null(await Stamp());
        Assert.Equal(HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{id}/avatar")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().PutAsync("/api/account/avatars?name=a", new ByteArrayContent("UnityFS"u8.ToArray()))).StatusCode);
        foreach (byte[] wrong in new[] { [], "PK no zip"u8.ToArray(), "<b>"u8.ToArray(), Zip(("manifest.json", "{}")) }) Assert.Equal(HttpStatusCode.BadRequest, (await Put("x.avatar", wrong)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Put("x", new byte[AvatarFiles.MostBytes + 1])).StatusCode);

        async Task<JsonArray> Added(string name, byte[] file) => (await App.Json(await Put(name, file))).AsArray();
        var kept = await Added("../../My <Avatar>.avatar", "UnityFS from PC"u8.ToArray());
        Assert.Equal(("My <Avatar>", await Stamp(), true), ((string?)kept[0]!["name"], (string?)kept[0]!["stamp"], (bool)kept[0]!["picked"]!));
        Assert.Equal("UnityFS from PC", await ann.GetStringAsync($"/api/scores/{id}/avatar"));
        // A second one, from the bundle in a Quest file. Replays stay with the first until the other is picked
        kept = await Added("アバター" + new string('é', 60) + ".qavatar", Zip(("avatar.json", "{}"), ("quest", "UnityFS from Quest")));
        Assert.StartsWith("アバターé", (string?)kept[1]!["name"]);
        Assert.Equal((string?)kept[0]!["stamp"], await Stamp());
        string second = (string)kept[1]!["stamp"]!;
        Assert.Equal(HttpStatusCode.OK, (await browser.PutAsync($"/api/account/avatars/{second}/pick", null)).StatusCode);
        Assert.Equal(second, await Stamp());
        Assert.Equal("UnityFS from Quest", await ann.GetStringAsync($"/api/scores/{id}/avatar"));
        // Not a third, but a newer file of the same name
        Assert.Equal(HttpStatusCode.BadRequest, (await Put("a.vrm", "glTF a person"u8.ToArray())).StatusCode);
        kept = await Added("My <Avatar>.avatar", "UnityFS newer"u8.ToArray());
        Assert.Equal(2, kept.Count);
        Assert.Equal(second, await Stamp());

        // Who watches gets their own files, and nobody else does
        string first = (string)kept.Single(a => (string?)a!["stamp"] != second)!["stamp"]!;
        Assert.Equal("UnityFS newer", await browser.GetStringAsync("/api/account/avatars/" + first));
        await app.Headset("Bob");
        var other = app.CreateClient();
        foreach (var expected in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NotFound })
        {
            Assert.Equal(expected, (await other.GetAsync("/api/account/avatars/" + first)).StatusCode);
            other.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(2));
        }
        Assert.Equal(HttpStatusCode.NotFound, (await other.PutAsync($"/api/account/avatars/{first}/pick", null)).StatusCode);
        // Without the picked one, replays show the one that is left
        Assert.Single((await App.Json(await browser.DeleteAsync("/api/account/avatars/" + second))).AsArray());
        Assert.Equal(first, await Stamp());
        Assert.Empty((await App.Json(await browser.DeleteAsync("/api/account/avatars/" + first))).AsArray());
        Assert.Null(await Stamp());

        // It goes with the account
        await Put("a.vrm", "glTF a person"u8.ToArray());
        await browser.PutAsync($"/api/account/avatars/{await Stamp()}/pick", null);
        app.Services.GetRequiredService<HighSaber.Server.Accounts.DeletionService>().Erase(1);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(app.Data, "avatars")));
    }

    [Fact]
    public async Task A_replay_shows_the_avatar_that_was_worn()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        await app.Headset("Bob");
        HttpClient Browser(long player)
        {
            var browser = app.CreateClient();
            browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(player));
            return browser;
        }
        HttpClient hers = Browser(1), his = Browser(2);
        byte[] worn = "UnityFS a cat"u8.ToArray(), dog = "UnityFS a dog"u8.ToArray();
        var file = HighSaber.Server.Bsrp.BsrpFile.Read(Fixtures.Bsrp(Fixtures.Replay()));
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(worn));
        file["INFO"] = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { mod = "HighSaber 0.1.36", avatar = new { name = "Cat", bytes = worn.Length, sha256 = sha } });
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(file.Write()))))["id"]!;
        async Task Put(HttpClient who, string name, byte[] avatar) => Assert.Equal(HttpStatusCode.OK, (await who.PutAsync("/api/account/avatars?name=" + name, new ByteArrayContent(avatar))).StatusCode);
        async Task<(bool Here, string? Avatar)> Seen()
        {
            var scene = await App.Json(await ann.GetAsync($"/api/scores/{id}/scene"));
            Assert.Equal("Cat", (string?)scene["worn"]!["name"]);
            var got = await ann.GetAsync($"/api/scores/{id}/avatar");
            Assert.Equal(got.StatusCode == HttpStatusCode.OK, scene["avatar"] != null);
            return ((bool)scene["worn"]!["here"]!, got.IsSuccessStatusCode ? await got.Content.ReadAsStringAsync() : null);
        }
        Assert.Equal((false, null), await Seen());
        // Somebody else's file only when it is the very same one, not because of its name
        await Put(his, "Cat.avatar", dog);
        Assert.Equal((false, null), await Seen());
        await Put(his, "Mine.avatar", worn);
        Assert.Equal((true, "UnityFS a cat"), await Seen());
        // Made private, his serves only his own replays
        async Task<JsonNode> His(string name) => (await App.Json(await his.GetAsync("/api/account/avatars"))).AsArray().First(a => (string?)a!["name"] == name)!;
        string stamp = (string)(await His("Mine"))["stamp"]!;
        Assert.True((bool)(await His("Mine"))["shared"]!);
        Assert.Equal(HttpStatusCode.OK, (await his.PutAsync($"/api/account/avatars/{stamp}/shared?on=false", null)).StatusCode);
        Assert.False((bool)(await His("Mine"))["shared"]!);
        Assert.Equal((false, null), await Seen());
        Assert.Equal(HttpStatusCode.NotFound, (await his.PutAsync("/api/account/avatars/nothing/shared?on=true", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await his.PutAsync($"/api/account/avatars/{stamp}/shared?on=true", null)).StatusCode);
        Assert.Equal((true, "UnityFS a cat"), await Seen());
        // Her own of that name comes first, and the one she picked is only for replays that don't say
        await Put(hers, "Dog.avatar", dog);
        Assert.Equal((true, "UnityFS a cat"), await Seen());
        await Put(hers, "cat.vrm", "glTF a cat"u8.ToArray());
        Assert.Equal((true, "glTF a cat"), await Seen());
        // She can keep others from seeing her avatar in her replays. She still sees it there herself
        Assert.True((bool)(await App.Json(await hers.GetAsync("/api/account/avatar-settings")))["shown"]!);
        Assert.Equal(HttpStatusCode.OK, (await hers.PutAsync("/api/account/avatar-settings?shown=false", null)).StatusCode);
        Assert.False((bool)(await App.Json(await hers.GetAsync("/api/account/avatar-settings")))["shown"]!);
        Assert.Null((await App.Json(await his.GetAsync($"/api/scores/{id}/scene")))["avatar"]);
        Assert.Equal(HttpStatusCode.NotFound, (await his.GetAsync($"/api/scores/{id}/avatar")).StatusCode);
        Assert.NotNull((await App.Json(await hers.GetAsync($"/api/scores/{id}/scene")))["avatar"]);
        Assert.Equal("glTF a cat", await (await hers.GetAsync($"/api/scores/{id}/avatar")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_quest_avatar_uploaded_in_its_zip_is_found_by_the_zip_that_the_recording_names()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        await app.Headset("Bob");
        var bob = app.CreateClient();
        bob.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(2));
        byte[] fox;
        using (var bytes = new MemoryStream())
        {
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true)) { using var to = zip.CreateEntry("fox.avatar").Open(); to.Write("UnityFS a fox"u8); }
            fox = bytes.ToArray();
        }
        Assert.Equal(HttpStatusCode.OK, (await bob.PutAsync("/api/account/avatars?name=Fox.qavatar", new ByteArrayContent(fox))).StatusCode);
        var file = HighSaber.Server.Bsrp.BsrpFile.Read(Fixtures.Bsrp(Fixtures.Replay()));
        file["INFO"] = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { mod = "HighSaber 0.1.36", avatar = new { name = "Fox", bytes = fox.Length, sha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fox)) } });
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(file.Write()))))["id"]!;
        Assert.True((bool)(await App.Json(await ann.GetAsync($"/api/scores/{id}/scene")))["worn"]!["here"]!);
        Assert.Equal("UnityFS a fox", await (await ann.GetAsync($"/api/scores/{id}/avatar")).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("[]"), InlineData("{}"), InlineData("no"), InlineData("{\"avatar\":3}"), InlineData("{\"avatar\":{\"name\":\"a\",\"bytes\":1,\"sha256\":\"../1\"}}"), InlineData("{\"avatar\":{\"name\":\"\\ud800\",\"sha256\":1}}")]
    public void What_an_upload_says_about_avatars_is_checked(string info) => Assert.Null(AvatarFiles.Note.Read(System.Text.Encoding.UTF8.GetBytes(info)));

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
        Assert.Equal(["old one", "SY Prismatic"], kept["sabers"]!.AsArray().Select(one => (string?)one!["name"]));
        // The first one stays where it is until another is picked
        Assert.Equal("old one", (string?)kept["picks"]!["leftSaber"]);
        async Task<JsonNode> Pick(string place, string name) => await App.Json(await browser.PutAsync($"/api/account/reesabers/places/{place}?name={Uri.EscapeDataString(name)}", null));
        await Pick("leftSaber", "SY Prismatic");
        async Task<string[]> List() => [.. (await App.Json(await browser.GetAsync($"/api/scores/{id}/reesabers"))).AsArray().Select(p => $"{p!["name"]} {string.Join('+', p["hands"]!.AsArray())}")];
        Assert.Equal(["SY Prismatic left", "old one right", "Bomb "], await List());
        await Pick("rightSaber", "SY Prismatic");
        Assert.Equal(["SY Prismatic left+right", "Bomb "], await List());
        Assert.Equal(mine, await browser.GetByteArrayAsync($"/api/scores/{id}/reesabers/left.reesaber"));
        var drawn = (await App.Json(await browser.GetAsync($"/api/scores/{id}/scene")))["sabers"]!;
        Assert.Equal("blade", (string?)drawn["right"]![0]!["kind"]);
        Assert.NotNull(drawn["notes"]!["bomb"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsync("/api/account/reesabers/places/leftSaber?name=Nothing", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PutAsync("/api/account/reesabers/places/hat?name=Bomb", null)).StatusCode);

        // Each kind of note has its own, or the game's
        string Notes(double z) => $$"""{"Roots":[{{string.Join(',', new[] { 7, 8, 9 }.Select(type => $$"""{"Type":{{type}},"Modules":[{{Blade.Replace("\"zOffsetTo\":1", "\"zOffsetTo\":" + z.ToString(System.Globalization.CultureInfo.InvariantCulture))}}]}"""))}}]}""";
        for (int i = 1; i <= 4; i++) Assert.Equal(HttpStatusCode.OK, (await Put($"n{i}.json", Encoding.UTF8.GetBytes(Notes(i / 2.0)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put("n5.json", Encoding.UTF8.GetBytes(Notes(1)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put("n4.json", Encoding.UTF8.GetBytes(Notes(2)))).StatusCode);
        await Pick("rightArrow", "n2");
        await Pick("leftDot", "n3");
        await Pick("rightDot", "");
        drawn = (await App.Json(await browser.GetAsync($"/api/scores/{id}/scene")))["sabers"]!;
        double Long(string hand, string part) => (double)drawn[hand]![part]![0]!["size"]![1]!;
        Assert.Equal([.5, .5, 1.5, 1.5, 1, 1], [Long("notes", "note"), Long("notes", "arrow"), Long("notes", "dotNote"), Long("notes", "dot"), Long("rightNotes", "note"), Long("rightNotes", "arrow")]);
        Assert.Empty(drawn["rightNotes"]!["dotNote"]!.AsArray());
        Assert.Null(drawn["rightNotes"]!["dot"]);

        // Four sabers of up to 8 MB, but not all of them that big
        byte[] Heavy(int bytes) => [.. Encoding.UTF8.GetBytes(Preset()[..^1]), .. Enumerable.Repeat((byte)' ', bytes), (byte)'}'];
        byte[] Stuffed(int bytes)
        {
            using var made = new MemoryStream();
            using (var zip = new ZipArchive(made, ZipArchiveMode.Create, true))
            {
                using (var to = new StreamWriter(zip.CreateEntry("preset.json").Open())) to.Write(Preset());
                using var picture = zip.CreateEntry("textures/a.png", CompressionLevel.NoCompression).Open();
                picture.Write(new byte[bytes]);
            }
            return made.ToArray();
        }
        await browser.DeleteAsync("/api/account/reesabers/sabers/old%20one");
        const int big = 8 * 1024 * 1024 - 2000;
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.BadRequest], [(await Put("a", Stuffed(big))).StatusCode, (await Put("b", Stuffed(big))).StatusCode, (await Put("b", Stuffed(big))).StatusCode, (await Put("c", Heavy(5000))).StatusCode, (await Put("c", Stuffed(big))).StatusCode]);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put("d", Heavy(1))).StatusCode);

        kept = await App.Json(await browser.DeleteAsync("/api/account/reesabers/notes/n3"));
        Assert.Equal(["n1", "n2", "n4"], kept["notes"]!.AsArray().Select(one => (string?)one!["name"]));
        Assert.Equal("n1", (string?)kept["picks"]!["leftDot"]);
        Assert.Null(kept["picks"]!["rightDot"]);
    }

    /// <summary>A long thin box as a model. Along: from the hand to its tip.</summary>
    static string Box(float from, float to) => string.Join('\n', new[] { (-.01f, -.01f), (.01f, -.01f), (0, .02f) }.SelectMany(p => new[] { from, to }.Select(z => FormattableString.Invariant($"v {p.Item1} {p.Item2} {z}")))) + "\nf 1 2 4\nf 1 4 3\nf 3 4 6\nf 3 6 5\nf 5 6 2\nf 5 2 1\n";
    static string ModelPreset(string trail) => """{"ModVersion":"0.4.0","Version":1,"Modules":[{"ModuleId":"reezonate.custom-model","Version":1,"Config":{"Enabled":true,"MeshSettings":{"modelId":"a.obj"}},"Children":[]}""" + trail + "]}";
    const string Trail = """,{"ModuleId":"reezonate.simple-trail","Version":1,"Config":{"Enabled":true,"MeshSettings":{"TrailLength":0.2},"MaterialSettings":{"trailType":1,"width":0.5,"offset":1.0,"generalSettings":{"customTextureId":"t.png","blendingMode":0,"uvScroll":{"x":0,"y":2}},"maskSettings":{"widthMappings":{"alphaOverValue":{"interpolationType":1,"controlPoints":[{"time":0,"value":1},{"time":1,"value":0}]}}}}},"Children":[]}""";

    [Theory]
    [InlineData(0, 1, "fine", false)]
    [InlineData(0, -1, "turned", true)]
    [InlineData(-3, -2.5, "short", false)]
    public async Task A_new_saber_is_tried_on_a_map_and_turned_when_it_is_backwards(float from, float to, string state, bool turned)
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        var browser = app.CreateClient();
        browser.DefaultRequestHeaders.Add("Cookie", "highsaber_session=" + app.Services.GetRequiredService<Store>().AddSession(1));
        long id = (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(Fixtures.Bsrp(Fixtures.Replay())))))["id"]!;
        async Task<string?> Upload(string box)
        {
            string? check = (string?)(await App.Json(await browser.PutAsync("/api/account/reesabers?name=one", new ByteArrayContent(Zip(("preset.json", ModelPreset(Trail)), ("geometry/a.obj", box))))))["sabers"]![0]!["check"];
            for (int i = 0; check == "waiting" && i < 200; i++) { await Task.Delay(50); check = (string?)(await App.Json(await browser.GetAsync("/api/account/reesabers")))["sabers"]![0]!["check"]; }
            return check;
        }
        async Task<JsonNode> Part(string kind) => (await App.Json(await ann.GetAsync($"/api/scores/{id}/scene")))["sabers"]!["left"]!.AsArray().First(p => (string?)p!["kind"] == kind)!;
        Assert.Equal(state, await Upload(Box(from, to)));
        Assert.Equal(turned, (await Part("model"))["way"]!.AsArray().Count > 0);
        if (turned) Assert.Equal(180, (float)(await Part("model"))["way"]![0]![3]!);
        // A right one under the same name isn't turned any more
        Assert.Equal("fine", await Upload(Box(0, 1)));
        Assert.Empty((await Part("model"))["way"]!.AsArray());
    }

    [Fact]
    public void A_trail_comes_with_its_picture_and_what_is_across_it()
    {
        string picture = Convert.ToBase64String(HighSaber.Server.Community.EventPictures.Png([.. Enumerable.Repeat((byte)255, 4 * 4 * 4)], 4, 4));
        SaberLook.Part? Read(string pictures) => SaberLook.Read(Encoding.UTF8.GetBytes("{\"left\":{\"name\":\"a\",\"preset\":" + ModelPreset(Trail) + ",\"pictures\":" + pictures + "}}"))?.Left?.Single();
        var band = Read("{\"t.png\":\"" + picture + "\"}")!.Band!;
        Assert.Equal((false, 0, 0), (band.Faces, band.Mix, band.Picture!.File));
        Assert.Equal([0f, 2f], band.Picture.Moves);
        Assert.Equal([0f, 1f, 1f, 0f], band.Alpha);
        Assert.Null(band.Opacity);
        // As wide as this it is nothing without its picture. What isn't a picture is none
        foreach (string none in new[] { "{}", """{"t.png":"AAAA"}""", """{"t.png":5}""", """{"t.png":"iVBORw0KGgoAAAAA"}""" }) Assert.Null(Read(none));
    }
}
