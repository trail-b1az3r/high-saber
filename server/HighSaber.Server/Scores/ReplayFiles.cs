using System.Threading.Channels;
using HighSaber.Server.Bsrp;

namespace HighSaber.Server.Scores;

/// <summary>Stored recordings, one BSRP per score. They are saved quickly first; <see cref="ReplayPacker"/> makes them smaller later.</summary>
public sealed class ReplayFiles(string folder)
{
    readonly Lock writing = new();
    readonly Channel<long> loose = Channel.CreateUnbounded<long>();

    string PathOf(long score) => Path.Combine(folder, score + ".bsrp");

    public void Save(long score, BsrpFile file)
    {
        Directory.CreateDirectory(folder);
        byte[] bytes = file.Pack(small: false);
        lock (writing) Replace(score, bytes);
        loose.Writer.TryWrite(score);
    }

    void Replace(long score, byte[] bytes)
    {
        string temporary = PathOf(score) + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, PathOf(score), true);
    }

    public bool Has(long score) => File.Exists(PathOf(score));

    public void Delete(long score) { lock (writing) File.Delete(PathOf(score)); }

    byte[]? Bytes(long score)
    {
        try { return File.ReadAllBytes(PathOf(score)); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    public BsrpFile? Load(long score) => Bytes(score) is { } file ? BsrpFile.Read(file) : null;

    /// <summary>The recording as it is stored, for the viewer's browser to unpack. Null when it is stored in another way.</summary>
    public byte[]? Packed(long score) => Bytes(score) is { } file ? BsrpFile.StoredRecording(file) : null;

    public IAsyncEnumerable<long> LooseAsync(CancellationToken cancel) => loose.Reader.ReadAllAsync(cancel);

    /// <summary>Finds the files that were never packed, such as those of older versions.</summary>
    public void FindLoose()
    {
        if (!Directory.Exists(folder)) return;
        Span<byte> start = stackalloc byte[8];
        foreach (string path in Directory.EnumerateFiles(folder, "*.bsrp"))
        {
            if (!long.TryParse(Path.GetFileNameWithoutExtension(path), out long score)) continue;
            using var file = File.OpenRead(path);
            if (file.ReadAtLeast(start, 8, false) == 8 && !BsrpFile.IsSmall(start)) loose.Writer.TryWrite(score);
        }
    }

    /// <summary>Makes a file as small as it gets. The old one only goes when the new one holds exactly the same.</summary>
    /// <returns>Both sizes, or null when there was nothing to do.</returns>
    public (int Before, int After)? Pack(long score)
    {
        if (Bytes(score) is not { } old || BsrpFile.IsSmall(old)) return null;
        var file = BsrpFile.Read(old);
        byte[] small = file.Pack(small: true);
        if (!BsrpFile.Read(small).HasSame(file)) throw new BsrpException("Packing changed the replay.");
        lock (writing)
        {
            // It may have been deleted or replaced meanwhile, and a deleted score's number can be used again
            if (Bytes(score) is not { } now || !now.AsSpan().SequenceEqual(old)) return null;
            Replace(score, small);
        }
        return (old.Length, small.Length);
    }

    /// <summary>Half written files of a server that was stopped.</summary>
    public void DeleteLeftovers()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.tmp").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))) file.Delete();
    }
}

/// <summary>Packs replays one after the other. It takes seconds each, too long to let a headset wait for.</summary>
public sealed class ReplayPacker(ReplayFiles files, ILogger<ReplayPacker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        await Task.Yield();
        files.FindLoose();
        await foreach (long score in files.LooseAsync(stopping))
        {
            try { if (files.Pack(score) is { } sizes) log.LogInformation("Packed the replay of score {Score}: {Before} to {After} bytes", score, sizes.Before, sizes.After); }
            catch (Exception e) { log.LogWarning("The replay of score {Score} stays as it is: {Reason}", score, e.Message); }
        }
    }
}
