using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HighSaber.PC.Server;
using Xunit;

public class SabersTests : IDisposable {
    private readonly string folder;

    public SabersTests() {
        ZipFixture.Install();
        folder = Path.Combine(Path.GetTempPath(), "hs-sabers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
    }

    public void Dispose() { try { Directory.Delete(folder, true); } catch { } }

    private string Write(string name, byte[] bytes) {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private const string Saber = "{\"Name\":\"Blue\",\"Modules\":[],\"Roots\":[{\"Type\":0,\"Name\":\"blade\"}]}";
    private const string Notes = "{\"Modules\":[],\"Roots\":[{\"Type\":7}]}";

    [Fact]
    public void FindsReesabersAndPresetsFolderJson() {
        Write("a.reesaber", ZipFixture.Make(("preset.json", Saber)));
        Write("Presets/b.json", System.Text.Encoding.UTF8.GetBytes(Saber));
        Write("Presets/c.txt", System.Text.Encoding.UTF8.GetBytes(Saber));
        var found = Sabers.FindPresets(new[] { folder });
        Assert.Equal(new[] { "a", "b" }, found.Select(p => p.Name).ToArray());
    }

    [Fact]
    public void ReadsTheZippedPresetWithoutSpaces() {
        var file = Write("a.reesaber", ZipFixture.Make(("preset.json", "{ \"Modules\": [], \"Roots\": [ ] }")));
        Assert.Equal("{\"Modules\":[],\"Roots\":[]}", Sabers.ReadPreset(file));
    }

    [Fact]
    public void PlainJsonPresetIsAcceptedAndBomStripped() {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(System.Text.Encoding.UTF8.GetBytes(Saber)).ToArray();
        Assert.Equal(Saber.Replace(" ", ""), Sabers.ReadPreset(Write("old.json", bytes)));
    }

    [Fact]
    public void NotAPresetGivesNothing() {
        Assert.Equal("", Sabers.ReadPreset(Write("x.reesaber", ZipFixture.Make(("preset.json", "{\"nothing\":1}")))));
        Assert.Equal("", Sabers.ReadPreset(Write("y.reesaber", System.Text.Encoding.UTF8.GetBytes("PK broken"))));
    }

    [Fact]
    public void ChoosesTheHandsNamedInSettings() {
        var blue = Write("Blue.reesaber", ZipFixture.Make(("preset.json", Saber)));
        var red = Write("Red.reesaber", ZipFixture.Make(("preset.json", Saber)));
        var presets = Sabers.FindPresets(new[] { folder });
        var settings = Write("settings.json", System.Text.Encoding.UTF8.GetBytes("{\"leftSaber\":\"Red.reesaber\",\"rightSaber\":\"Blue\"}"));
        var choice = Sabers.Choose(new[] { settings }, presets);
        Assert.Equal("Red", choice.Left);
        Assert.Equal("Blue", choice.Right);
    }

    [Fact]
    public void SingleSaberPresetIsUsedWhenSettingsNameNone() {
        Write("Only.reesaber", ZipFixture.Make(("preset.json", Saber)));
        var settings = Write("settings.json", System.Text.Encoding.UTF8.GetBytes("{\"enabled\":true}"));
        var choice = Sabers.Choose(new[] { settings }, Sabers.FindPresets(new[] { folder }));
        Assert.Equal("Only", choice.Left);
        Assert.Equal("Only", choice.Right);
    }

    [Fact]
    public void NotesPresetGoesToNotes() {
        Write("Dots.reesaber", ZipFixture.Make(("preset.json", Notes)));
        var settings = Write("settings.json", System.Text.Encoding.UTF8.GetBytes("{\"notes\":\"Dots.reesaber\"}"));
        var choice = Sabers.Choose(new[] { settings }, Sabers.FindPresets(new[] { folder }));
        Assert.Equal("Dots", choice.Notes);
        // Notes are not a saber, so they don't dress a hand
        Assert.Equal("", choice.Left);
    }

    [Fact]
    public void SectionHoldsThePresetsAndModelsOfTheHands() {
        var file = Write("Blue.reesaber", ZipFixture.Make(
            ("preset.json", "{\"Modules\":[],\"Roots\":[{\"Type\":0,\"modelId\":\"Cube.obj\"}]}"),
            ("geometry/Cube.obj", "v 0 0 0")));
        var presets = new List<SaberPreset> { new SaberPreset { Name = "Blue", File = file } };
        var section = Sabers.SaberSection(new SaberChoice { Left = "Blue", Right = "Blue" }, presets);
        Assert.StartsWith("{\"left\":{\"name\":\"Blue\",\"preset\":", section);
        Assert.Contains("\"models\":{\"Cube.obj\":\"", section);
        Assert.DoesNotContain("\"right\"", section);
    }

    [Fact]
    public void UnknownPresetsGiveAnEmptySection() {
        Assert.Equal("", Sabers.SaberSection(new SaberChoice { Left = "Nope" }, new List<SaberPreset>()));
    }

    [Fact]
    public void ModelsOverTheLimitAreLeftOut() {
        var big = new string('a', (int)Sabers.MaxModel + 10);
        var file = Write("Big.reesaber", ZipFixture.Make(
            ("preset.json", "{\"Modules\":[],\"Roots\":[{\"Type\":0,\"modelId\":\"Big.obj\"}]}"),
            ("geometry/Big.obj", big)));
        var section = Sabers.SaberSection(new SaberChoice { Left = "Big" }, new List<SaberPreset> { new SaberPreset { Name = "Big", File = file } });
        Assert.DoesNotContain("\"models\"", section);
        Assert.Contains("\"preset\"", section);
    }
}

public class AvatarTests : IDisposable {
    private readonly string folder;

    public AvatarTests() {
        folder = Path.Combine(Path.GetTempPath(), "hs-avatar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Avatars"));
    }

    public void Dispose() { try { Directory.Delete(folder, true); } catch { } }

    [Fact]
    public void Sha256MatchesTheStandardVector() {
        var file = Path.Combine(folder, "abc.txt");
        File.WriteAllText(file, "abc");
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Avatar.Sha256(file));
    }

    [Fact]
    public void FindsTheWornAvatarByItsSettings() {
        File.WriteAllText(Path.Combine(folder, "settings.txt"), "other=1\navatar=Robot.avatar\r\n");
        File.WriteAllText(Path.Combine(folder, "Avatars", "Robot.avatar"), "abc");
        var worn = Avatar.Find(folder);
        Assert.NotNull(worn);
        Assert.Equal("Robot", worn.Name);
        Assert.Equal(3, worn.Bytes);
        Assert.Equal(64, worn.Sha256.Length);
    }

    [Fact]
    public void NothingWornGivesNothing() {
        File.WriteAllText(Path.Combine(folder, "settings.txt"), "avatar=\n");
        Assert.Null(Avatar.Find(folder));
    }

    [Fact]
    public void NamesWithFolderPartsAreRefused() {
        File.WriteAllText(Path.Combine(folder, "settings.txt"), "avatar=../secret.avatar\n");
        Assert.Null(Avatar.Find(folder));
    }

    [Fact]
    public void MissingFileGivesNothing() {
        File.WriteAllText(Path.Combine(folder, "settings.txt"), "avatar=Gone.avatar\n");
        Assert.Null(Avatar.Find(folder));
    }
}

public class TricksTests {
    [Fact]
    public void WritesFourDecimalsAndSkipsShortStretches() {
        var stretch = new TrickStretch();
        stretch.Times.AddRange(new[] { 1.23456f, 2f });
        stretch.Poses.AddRange(new[] { 0f, 1f, 2f, 0f, 0f, 0f, 1f, 0f, 1f, 2f, 3f, 0f, 0f, 0f });
        var short1 = new TrickStretch();
        short1.Times.Add(5f);
        var json = TrickSection.Write(new IList<TrickStretch>[] { new List<TrickStretch> { stretch, short1 }, new List<TrickStretch>() });
        Assert.Equal("{\"left\":[{\"t\":[1.2346,2],\"p\":[0,1,2,0,0,0,1,0,1,2,3,0,0,0]}],\"right\":[]}", json);
    }

    [Fact]
    public void NothingToWriteGivesNull() {
        Assert.Null(TrickSection.Write(new IList<TrickStretch>[] { new List<TrickStretch>(), new List<TrickStretch>() }));
    }

    [Fact]
    public void StopsAtTheStretchLimit() {
        var many = new List<TrickStretch>();
        for (int i = 0; i < TrickSection.MaxStretches + 5; i++) {
            var s = new TrickStretch();
            s.Times.AddRange(new[] { 0f, 1f });
            many.Add(s);
        }
        var json = TrickSection.Write(new IList<TrickStretch>[] { many, new List<TrickStretch>() });
        int count = System.Text.RegularExpressions.Regex.Matches(json, "\"t\":").Count;
        Assert.Equal(TrickSection.MaxStretches, count);
    }
}
