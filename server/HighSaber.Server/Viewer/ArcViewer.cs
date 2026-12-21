using System.Security.Cryptography;

namespace HighSaber.Server.Viewer;

public sealed class ViewerOptions
{
    /// <summary>A web build of ArcViewer of your own. Empty: the published one is fetched once and kept in the data folder.</summary>
    public string Folder { get; set; } = "";
    public bool Download { get; set; } = true;
}

/// <summary>
/// ArcViewer (https://github.com/AllPoland/ArcViewer, GPL-3.0) shows the replays. It isn't part of HighSaber's code: this gets the
/// author's own web build, always the same version, and refuses anything else.
/// </summary>
public sealed class ArcViewer(ViewerOptions options, string dataFolder, IHttpClientFactory clients, ILogger<ArcViewer> log) : BackgroundService
{
    /// <summary>The published build of 0.8.1, made from source commit a7b2d984f91346ade9f25e523afb5ed67cb2cb84.</summary>
    public const string Version = "0.8.1", Commit = "c776256497b66f7c91a74162cfcd943b0f45ee2e";
    static readonly (string Path, long Size, string Sha256)[] Files =
    [
        ("Build/ArcViewer.loader.js", 26454, "2769eb0812302c6b034f7cacadf203f3d69469ab7fba7bfc1aae29953666fcbb"),
        ("Build/ArcViewer.framework.js", 488893, "388c046b76ea0d6545f304bfb8eb539079b52e991f6039c05d2f2a2d97cd8324"),
        ("Build/ArcViewer.data", 26034190, "519fa75d48f8b62c05eab2e1d040974387680b13227dc1b9834c4ab1274e591c"),
        ("Build/ArcViewer.wasm", 53532096, "e2a52b226c41db8301c17ca1bb9128cb819228afb6369fdcf18d841de1e49092"),
        ("TemplateData/Scripts/oggdecode.js", 251739, "58699f2322ae5a09cde8787a062814b1babe0616c9e4a34cd70c8c6ca9ddcb32"),
        ("TemplateData/SFX/Hitsounds/ChromapperTick.wav", 97870, "2ef0501909a2a36fe8d3adae6f5d3cb7d162476f95b9ae13172277d7ed70b55f"),
        ("TemplateData/SFX/Hitsounds/GalxHitsound.wav", 104350, "2749bd9e9897b0c90d78aa03e3bafa068535713377d56f9cea7c984a3171d09f"),
        ("TemplateData/SFX/Hitsounds/OsuHitsound.wav", 100282, "7ac115a8ecb425237e465a8d0b54d87f0cda616ab050945bfeae2d8e6560f3bb"),
        ("TemplateData/SFX/Hitsounds/RabbitViewerTick.wav", 102374, "e7dc5a0bbf219cab753c7159c735d3ceacc1cf6a6e50e09fb74f4d8512a32ec7"),
        ("TemplateData/SFX/Hitsounds/ThumpyHitsound.wav", 103318, "6a509b2ea812ff1e2192efcca660e492e1338f5e16f98415873d7a1ff6d5b326"),
        ("TemplateData/SFX/BadHitsounds/BloopBadHitsound.wav", 12806, "fcc75a61401fbb61242039f0521d8a6e4c679d76096938e2701ce31c89f38b59"),
        ("TemplateData/SFX/BadHitsounds/FunkyBadHitsound.wav", 166592, "29d860968adb745c6a3f3a04f1694d25e6f53e3a777b97eb7064adbe61b926cf"),
        ("TemplateData/SFX/BadHitsounds/RecordScratchBadHitsound.wav", 122644, "e3a76dd6c0581e95c298052b6c8f96f75528982926880f21a8465e9500283ab5"),
        ("TemplateData/SFX/BadHitsounds/VineBoomBadHitsound.wav", 553520, "b0a5bf289b48f5856330100419c3153f58701f67874b7b9b9cc7a1de0dd499fd"),
    ];
    long fetched;

    public string Folder { get; } = options.Folder.Length > 0 ? Path.GetFullPath(options.Folder) : Path.Combine(dataFolder, "arcviewer", Version);
    public bool Ready { get; private set; }
    /// <summary>0 to 1 while it's being fetched.</summary>
    public double Progress => Math.Min(1, Interlocked.Read(ref fetched) / (double)Files.Sum(f => f.Size));
    public string? Error { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await Task.Yield();
        if (options.Folder.Length > 0)
        {
            Ready = File.Exists(Path.Combine(Folder, "Build/ArcViewer.loader.js"));
            if (!Ready) log.LogError("There is no web build of ArcViewer in {Folder}", Folder);
        }
        // Files get their name only once they are complete and checked
        else if (Files.All(f => new FileInfo(Path.Combine(Folder, f.Path)) is { Exists: true } file && file.Length == f.Size)) Ready = true;
        else if (options.Download)
        {
            for (var wait = TimeSpan.FromSeconds(10); !Ready; wait = TimeSpan.FromSeconds(Math.Min(600, wait.TotalSeconds * 2)))
            {
                try { await FetchAsync(stop); Ready = true; Error = null; log.LogInformation("The replay viewer is ready"); }
                catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException || e is OperationCanceledException && !stop.IsCancellationRequested)
                {
                    Error = "The replay viewer couldn't be downloaded yet. HighSaber keeps trying.";
                    log.LogWarning("ArcViewer could not be fetched: {Reason}", e.Message);
                    await Task.Delay(wait, stop);
                }
            }
        }
    }

    async Task FetchAsync(CancellationToken stop)
    {
        using var http = clients.CreateClient("arcviewer");
        Interlocked.Exchange(ref fetched, 0);
        foreach (var (path, size, sha) in Files)
        {
            string target = Path.Combine(Folder, path), temporary = target + ".part";
            if (new FileInfo(target) is { Exists: true } file && file.Length == size) { Interlocked.Add(ref fetched, size); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var from = await http.GetStreamAsync($"https://raw.githubusercontent.com/AllPoland/ArcViewer/{Commit}/{path}", stop))
                await using (var to = File.Create(temporary))
                {
                    var buffer = new byte[81920];
                    long left = size;
                    int read;
                    while ((read = await from.ReadAsync(buffer, stop)) > 0)
                    {
                        if ((left -= read) < 0) break;
                        hash.AppendData(buffer, 0, read);
                        await to.WriteAsync(buffer.AsMemory(0, read), stop);
                        Interlocked.Add(ref fetched, read);
                    }
                }
                if (Convert.ToHexStringLower(hash.GetHashAndReset()) != sha) { File.Delete(temporary); throw new InvalidDataException($"{path} is not the expected file."); }
            }
            File.Move(temporary, target, true);
        }
    }
}
