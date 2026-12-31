using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HighSaber.PC.Server;
using Xunit;

public class EventPlaylistTests : IDisposable {
    private static readonly string A = new string('a', 40), B = new string('b', 40), C = new string('c', 40), D = new string('d', 40);
    private readonly string _levels = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    public EventPlaylistTests() => ZipFixture.Install();
    public void Dispose() { if (Directory.Exists(_levels)) Directory.Delete(_levels, true); }

    private static byte[] Good => ZipFixture.Make(("Info.dat", "{}"), ("song.egg", "la"), ("empty.txt", ""), ("../out.txt", "no"), ("inside/a.dat", "no"), ("/abs", "no"), ("..", "no"));

    private static List<PlaylistMap> Maps() => EventPlaylist.Read(Encoding.UTF8.GetBytes(
        $@"{{""songs"":[{{""hash"":""{A.ToUpper()}"",""key"":""2C7D6"",""songName"":""Up/../Down: \""Söng\"""",""levelAuthorName"":""M?""}},{{""hash"":""{B}"",""songName"":""Second""}},
           {{""hash"":""{A}""}},{{""hash"":""../../etc""}},7,{{""hash"":""{C}"",""key"":""../1"",""songName"":""Third""}},{{""hash"":""{D}"",""key"":""4""}}]}}"));

    [Fact]
    public void ReadsEachMapOnceByItsHash() {
        var maps = Maps();
        Assert.Equal(new[] { A, B, C, D }, maps.Select(m => m.Hash));
        Assert.Equal("2c7d6 (Up..Down Söng - M)", EventPlaylist.FolderOf(maps[0]));
        Assert.Equal(C + " (Third - )", EventPlaylist.FolderOf(maps[2]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("{\"songs\":5}")]
    public void SomethingElseHasNoMaps(string text) => Assert.Empty(EventPlaylist.Read(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void UnpacksOnlyFilesOfTheMapItself() {
        Assert.Equal("", EventPlaylist.Unpack(Good, _levels, "one"));
        Assert.Equal(new[] { "Info.dat", "empty.txt", "song.egg" }, Directory.GetFileSystemEntries(Path.Combine(_levels, "one")).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Single(Directory.GetFileSystemEntries(_levels));
    }

    [Fact]
    public void LeavesNothingOfWhatIsNoMap() {
        Assert.Equal("The download is no map.", EventPlaylist.Unpack(ZipFixture.Make(("song.egg", "la")), _levels, "two"));
        Assert.Equal("The download is no map.", EventPlaylist.Unpack(Encoding.UTF8.GetBytes("<html>"), _levels, "two"));
        var damaged = ZipFixture.Make(("Info.dat", new string('x', 500)));
        for (int i = 40; i < 46; i++) damaged[i] = 0xFF;
        Assert.Equal("The download is damaged.", EventPlaylist.Unpack(damaged, _levels, "two"));
        Assert.Empty(Directory.Exists(_levels) ? Directory.GetFileSystemEntries(_levels) : new string[0]);
    }

    [Fact]
    public async Task InstallsWhatItCanAndSaysWhatIsMissing() {
        var steps = new List<int>();
        Task<MapZip> Fetch(PlaylistMap map) => Task.FromResult(map.Hash == B ? new MapZip { Status = 404 } : new MapZip { Status = 200, Body = Good });
        var result = await EventPlaylist.Install(Maps(), _levels, Fetch, steps.Add);
        Assert.Equal(3, result.Added);
        Assert.Equal(new[] { 0, 1, 2, 3 }, steps);
        Assert.Equal("3 maps downloaded. Missing: Second. The map isn't on BeatSaver anymore.", EventPlaylist.Summary(result));
        result = await EventPlaylist.Install(Maps(), _levels, Fetch, _ => { });
        Assert.Equal((3, 0), (result.Had, result.Added));
    }

    [Fact]
    public async Task WithoutInternetItSoonStops() {
        int asked = 0;
        var result = await EventPlaylist.Install(Maps(), _levels, _ => { asked++; return Task.FromResult(new MapZip()); }, _ => { });
        Assert.Equal(2, asked);
        Assert.Equal("Missing: Up..Down Söng, Second, Third and 1 more. BeatSaver can't be reached.", EventPlaylist.Summary(result));
    }

    [Fact]
    public void SaysWhatWasThere() {
        Assert.Equal("You have all of its maps.", EventPlaylist.Summary(new PlaylistResult { Had = 9 }));
        Assert.Equal("1 map downloaded, you had the other 8.", EventPlaylist.Summary(new PlaylistResult { Added = 1, Had = 8 }));
    }
}
