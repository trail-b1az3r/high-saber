using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Scores;

namespace HighSaber.Tests;

public sealed class SaberTests
{
    const string Red = """{"interpolationType":0,"controlPoints":[{"time":0,"value":{"r":1,"g":0,"b":0,"a":0.5}}]}""";
    const string Steps = """{"interpolationType":2,"controlPoints":[{"time":1,"value":0.25},{"time":0,"value":1}]}""";

    static string Module(string id, string config, string children = "") => $$"""{"ModuleId":"reezonate.{{id}}","Version":1,"Config":{ {{config}} },"Children":[{{children}}]}""";
    static string Blade(string more = "") => Module("blur-saber", $$"""
        "Enabled":true,"MeshSettings":{"zOffsetFrom":0.1,"zOffsetTo":1e99,"radius":0.02,"saberProfile":{{Steps}} },
        "MaterialSettings":{"cullMode":1,"renderQueue":3002,"maskSettings":{"bladeMappings":{"colorOverValue":{{Red}},"alphaOverValue":{{Steps}} } } } {{more}}
        """);
    static string Trail(bool on = true) => Module("simple-trail", $$"""
        "Enabled":{{(on ? "true" : "false")}},"MeshSettings":{"TrailLength":0.2},"MaterialSettings":{"width":0.05,"offset":1.0}
        """);
    static string Preset(string modules) => $$"""{"ModVersion":"0.4.0","Version":1,"LocalTransform":null,"Modules":[{{modules}}]}""";
    static SaberLook.Hands? Read(string json) => SaberLook.Read(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void A_preset_becomes_blades_and_trails()
    {
        string turned = """ "Enabled":true,"RotationSpeed":{"x":0,"y":0,"z":90},"LocalTransform":{"Position":{"x":0,"y":0.5,"z":0},"Rotation":{},"Scale":{"x":1,"y":1,"z":2}}""";
        var hands = Read($$"""{"left":{"name":"Mine","preset":{{Preset(Module("empty", turned, Blade() + "," + Trail()) + "," + Trail(on: false))}} } }""")!;
        Assert.Same(hands.Left, hands.Right);
        Assert.Equal(["blade", "trail"], hands.Left!.Select(p => p.Kind));
        var blade = hands.Left![0];
        Assert.Equal([0, .5f, 0, 0, 0, 0, 1, 1, 2, 0, 0, 90], Assert.Single(blade.Way));
        // The length was out of reach
        Assert.Equal([.1f, 1, .02f], blade.Size.Select((v, i) => i == 1 ? Math.Min(v, 1) : v));
        Assert.True(float.IsFinite(blade.Size[1]));
        // Jumps right at the next point, and the points are in order
        Assert.Equal([0, 1, 1, 1, 1, .25f], blade.Shape);
        Assert.Equal([0, 1, 0, 0, .5f], blade.Colors);
        Assert.Equal((true, 1, 3002), (blade.Own, blade.Side, blade.Order));
        Assert.Equal([.2f, .05f, 1], hands.Left![1].Size);
        Assert.False(hands.Left![1].Own);
    }

    [Fact]
    public void Colours_follow_the_saber_only_when_the_part_says_so()
    {
        SaberLook.Part Part(string more) => Read($$"""{"right":{"preset":{{Preset(Blade(more))}} } }""")!.Right![0];
        Assert.True(Part(""" ,"ForceColorOverride":true,"ColorOverride":{"type":3}""").Own);
        Assert.False(Part(""" ,"ForceColorOverride":true,"ColorOverride":{"type":0}""").Own);
        Assert.Null(Read($$"""{"right":{"preset":{{Preset(Blade())}} } }""")!.Left);
    }

    [Fact]
    public void Newer_files_with_roots_and_clones_work()
    {
        string clone = Module("clone", """ "Enabled":true,"Reference":{"Absolute":"0/0"}""");
        string roots = $$"""{"Roots":[{"Type":7,"Modules":[{{Blade()}},{{Blade()}}]},{"Type":0,"Modules":[{{Module("empty", "\"Enabled\":true", Blade())}},{{clone}}]}]}""";
        Assert.Equal(2, Read($$"""{"left":{"preset":{{roots}} } }""")!.Left!.Length);
        // A saber's preset can bring bombs of its own
        var bombs = Read($$"""{"left":{"preset":{"Roots":[{"Type":12,"Modules":[{{Blade()}}]}]} } }""")!;
        Assert.Null(bombs.Left);
        Assert.Single(bombs.Notes!.Bomb!);
    }

    [Fact]
    public void Notes_and_bombs_get_the_models_of_their_presets()
    {
        static string Model(string id, string more = "") => Module("custom-model", $$"""
            "Enabled":true,"MeshSettings":{"modelId":"{{id}}","scale":2,"inflate":10,"mirrorX":true},"MaterialSettings":{"color":{"r":0,"g":0,"b":1,"a":0.5},"opacity":1,"cullMode":1,"depthWrite":true,"renderQueue":2990} {{more}}
            """);
        string obj = Convert.ToBase64String("v 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nvn 0 0 1\nf 1//1 2//1 3//1 -1//1\n"u8);
        string notes = $$"""{"name":"n","preset":{"Roots":[{"Type":7,"Modules":[{{Model("a.obj")}},{{Model("gone.obj")}},{{Model("bad.obj")}}]},{"Type":13,"Modules":[{{Model("a.obj")}}]}]},"models":{"a.obj":"{{obj}}","bad.obj":"diAx"} }""";
        string bombs = $$"""{"name":"b","preset":{"Roots":[{"Type":12,"Modules":[{{Model("b.obj")}}]}]},"models":{"b.obj":"{{obj}}"} }""";
        var look = Read($$"""{"notes":{{notes}},"bombs":{{bombs}} }""")!;
        Assert.Null(look.Left);
        var note = Assert.Single(look.Notes!.Note!);
        Assert.Equal(new SaberLook.Model(0, .01f, false, true, true), note.Model);
        Assert.Equal([-2, 2, 2], note.Way[^1][6..9]);
        // Its blue stands for the colour of either hand. A bomb is as it is
        Assert.Equal((true, 1, 2990), (note.Own, note.Side, note.Order));
        Assert.False(look.Notes.Bomb![0].Own);
        Assert.NotNull(look.Notes.Link);
        Assert.Null(look.Notes.Arrow);
        // The same model once
        var mesh = Assert.Single(look.Meshes!);
        Assert.Equal((12, 12), (mesh.Points.Length, mesh.Normals.Length));
        Assert.Equal([0, 1, 2, 0, 2, 3], mesh.Faces);
    }

    [Fact]
    public void Models_in_both_formats_become_corners_and_faces()
    {
        // One triangle in a glTF file, on a part that is moved and twice as big
        byte[] numbers = [.. new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }.SelectMany(BitConverter.GetBytes), .. new ushort[] { 0, 1, 2, 0 }.SelectMany(BitConverter.GetBytes)];
        byte[] Gltf(string json, byte[] data)
        {
            byte[] text = Encoding.UTF8.GetBytes(json.PadRight((json.Length + 3) / 4 * 4));
            return [.. "glTF"u8, .. BitConverter.GetBytes(2), .. BitConverter.GetBytes(28 + text.Length + data.Length), .. BitConverter.GetBytes(text.Length), .. "JSON"u8, .. text, .. BitConverter.GetBytes(data.Length), .. "BIN\0"u8, .. data];
        }
        string Json(int count = 3, string more = "") => $$"""{"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0,"translation":[0,0,5],"scale":[2,2,2]}],"meshes":[{"primitives":[{"attributes":{"POSITION":0},"indices":1}]}],"accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5123,"count":{{count}},"type":"SCALAR"}],"bufferViews":[{"buffer":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":8}] {{more}} }""";
        var mesh = SaberModels.Read(Gltf(Json(), numbers))!;
        // Front to back, as ReeSabers has it, so its corners go round the other way
        Assert.Equal([0, 0, -5, 2, 0, -5, 0, 2, -5], mesh.Points);
        Assert.Equal([0, 2, 1], mesh.Faces);
        Assert.Equal([0, 0, -1], mesh.Normals[..3]);
        Assert.Null(SaberModels.Read(Gltf(Json(3000), numbers)));
        Assert.Null(SaberModels.Read(Gltf(Json(more: ""","extensionsRequired":["KHR_draco_mesh_compression"]"""), numbers)));
        Assert.Null(SaberModels.Read(Gltf("""{"scenes":[{"nodes":[0]}],"nodes":[{"children":[0]}]}""", numbers)));
        foreach (string text in new[] { "", "f 1 2 3", "v 1 2", "v 0 0 0\nf 1 1 9", "v nan 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3", "glTF" }) Assert.Null(SaberModels.Read(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("nothing")]
    [InlineData("""{"left":5}""")]
    [InlineData("""{"left":{"preset":{"Modules":[1,null,{"ModuleId":7},{"ModuleId":"reezonate.unknown","Config":[]}]}}}""")]
    public void Nonsense_is_no_saber(string json) => Assert.Null(Read(json));

    [Fact]
    public void Huge_presets_and_clones_of_themselves_end()
    {
        string self = Module("clone", """ "Enabled":true,"Reference":{"Absolute":"0"}""", Blade());
        Assert.InRange(Read($$"""{"left":{"preset":{{Preset(self)}} } }""")!.Left!.Length, 1, 48);
        Assert.Equal(48, Read($$"""{"left":{"preset":{{Preset(string.Join(",", Enumerable.Repeat(Blade(), 300)))}} } }""")!.Left!.Length);
        Assert.Null(SaberLook.Read(new byte[SaberLook.MaxBytes + 1]));
    }

    [Fact]
    public async Task The_viewer_gets_the_sabers_and_the_file_keeps_them()
    {
        using var app = new App();
        var ann = await app.Headset("Ann");
        string look = $$"""{"left":{"name":"<b>","preset":{{Preset(Blade())}} } }""";
        async Task<long> Send(byte[] file) => (long)(await App.Json(await ann.PostAsync("/api/scores", new ByteArrayContent(file))))["id"]!;
        long first = await Send(Fixtures.Bsrp(Fixtures.Replay(result: i => i % 9 == 5 ? ReplayDecoder.NoteEventType.miss : ReplayDecoder.NoteEventType.good), sabers: "{}"));
        Assert.Null((await App.Json(await ann.GetAsync($"/api/scores/{first}/scene")))["sabers"]);
        long id = await Send(Fixtures.Bsrp(Fixtures.Replay(), sabers: look));
        var scene = await App.Json(await ann.GetAsync($"/api/scores/{id}/scene"));
        Assert.Equal("blade", (string?)scene["sabers"]!["left"]![0]!["kind"]);
        Assert.DoesNotContain("<b>", scene["sabers"]!.ToJsonString());
        var kept = Server.Bsrp.BsrpFile.Read(await ann.GetByteArrayAsync($"/api/scores/{id}/replay.bsrp"));
        Assert.Equal(look, Encoding.UTF8.GetString(kept["REES"]!));
        // The run it beat is an attempt now
        Assert.Equal([$"{first}.bsor", $"{id}.bsrp"], Directory.GetFiles(app.Replays).Select(Path.GetFileName).Order());
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await ann.GetAsync($"/api/scores/{first}/replay.bsrp")).StatusCode);
    }
}
