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

    static byte[] Zip(string map)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            foreach (var (name, text) in new[] { ("info.dat", Info), ("Expert.dat", map) }) { using var file = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); file.Write(text); }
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
    public void BeatLeader_names_its_difficulties()
    {
        var board = JsonNode.Parse($$$"""{"song":{"id":"5509a","hash":"{{{Hash}}}","name":"Gone","difficulties":[{"modeName":"Standard","difficultyName":"Expert"},{"modeName":"Standard","difficultyName":"ExpertPlus"}]}}""");
        Assert.Equal(["Expert", "ExpertPlus"], BeatLeaderBatches.ReadRemoved(board, "5509a").Select(m => m.Difficulty));
        // Another map may answer to that name
        Assert.Empty(BeatLeaderBatches.ReadRemoved(board, "5509"));
    }
}
