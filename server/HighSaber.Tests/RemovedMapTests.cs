using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using HighSaber.Server.Maps;

namespace HighSaber.Tests;

public sealed class RemovedMapTests : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("removed").FullName;
    public void Dispose() => Directory.Delete(root, true);

    const string Info = """{"_songName":"Gone","_songSubName":"away","_songAuthorName":"Someone","_levelAuthorName":"Mapper","_beatsPerMinute":174,"_difficultyBeatmapSets":[{"_difficultyBeatmaps":[{"_beatmapFilename":"Expert.dat"}]}]}""";
    static readonly string Hash = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(Info + "{}")));

    sealed class Servers(byte[]? zip) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(
            request.RequestUri!.Host == "cdn.beatsaver.com" && zip != null ? new HttpResponseMessage { Content = new ByteArrayContent(zip) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    static byte[] Zip(string map, int mode = 0)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("info.dat", Info), ("Expert.dat", map) })
            {
                var entry = zip.CreateEntry(name);
                // The mode a zip from Unix carries, in the high half
                if (mode != 0) entry.ExternalAttributes = mode << 16;
                using var file = new StreamWriter(entry.Open(), new UTF8Encoding(false)); file.Write(text);
            }
        return stream.ToArray();
    }

    BeatSaverSource Source(byte[]? zip) => new(new(new Servers(zip)), root);

    [Fact]
    public async Task A_removed_map_comes_from_the_download_server()
    {
        var source = Source(Zip("{}"));
        Assert.Equal(new SongInfo(Hash, "", "Gone away", "Someone", "Mapper", $"https://cdn.beatsaver.com/{Hash}.jpg", 174, 0), await source.GetSongAsync(Hash, default));
        Assert.NotNull(await source.GetFolderAsync(Hash, default));
    }

    [Fact]
    public async Task Other_files_under_its_name_are_refused()
    {
        var source = Source(Zip("""{"other":1}"""));
        Assert.Null(await source.GetFolderAsync(Hash, default));
        Assert.Null(await source.GetSongAsync(Hash, default));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        Assert.Null(await Source(null).GetSongAsync(Hash, default));
    }

    [Fact]
    public async Task Files_that_a_zip_says_nobody_may_read_are_made_readable()
    {
        if (OperatingSystem.IsWindows()) return;
        string folder = (await Source(Zip("{}", 1)).GetFolderAsync(Hash, default))!;
        foreach (string file in Directory.EnumerateFiles(folder)) Assert.True(File.GetUnixFileMode(file).HasFlag(UnixFileMode.UserRead | UnixFileMode.UserWrite), file);
        // One that turned unreadable later is mended when the map is next used
        File.SetUnixFileMode(Path.Combine(folder, "Expert.dat"), UnixFileMode.None);
        Assert.Equal(folder, await Source(null).GetFolderAsync(Hash, default));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(folder, "Expert.dat")));
    }

    [Fact]
    public async Task A_damaged_map_is_downloaded_again_and_kept_when_that_fails()
    {
        string folder = (await Source(Zip("{}")).GetFolderAsync(Hash, default))!;
        File.WriteAllText(Path.Combine(folder, "info.dat"), "");
        Assert.False(MapHealth.IsWhole(folder));
        // BeatSaver can't be reached: the old files stay
        Assert.Equal(folder, await Source(null).GetFolderAsync(Hash, default));
        Assert.True(Directory.Exists(folder));
        Assert.Equal(folder, await Source(Zip("{}")).GetFolderAsync(Hash, default));
        Assert.True(MapHealth.IsWhole(folder));
        Assert.Single(Directory.EnumerateDirectories(root));
    }

    [Fact]
    public void BeatLeader_names_its_difficulties()
    {
        var board = JsonNode.Parse($$$"""{"song":{"id":"5509a","hash":"{{{Hash}}}","name":"Gone","difficulties":[{"modeName":"Standard","difficultyName":"Expert"},{"modeName":"Standard","difficultyName":"ExpertPlus"}]}}""");
        Assert.Equal(["Expert", "ExpertPlus"], BeatLeaderBatches.ReadRemoved(board, "5509a").Select(m => m.Difficulty));
        // Another map may answer to that name
        Assert.Empty(BeatLeaderBatches.ReadRemoved(board, "5509"));
    }
}
