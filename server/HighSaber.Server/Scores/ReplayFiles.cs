using System.Threading.Channels;
using HighSaber.Server.Bsrp;

namespace HighSaber.Server.Scores;

/// <summary>
/// Stored recordings. A best score has a BSRP: saved quickly first, and <see cref="ReplayPacker"/> makes it smaller later.
/// Every other run is an attempt, and those are ordinary BSOR files, except of players of whom everything is kept.
/// </summary>
public sealed class ReplayFiles(string folder)
{
    readonly Lock writing = new();
    readonly Channel<long> loose = Channel.CreateUnbounded<long>();

    string PathOf(long score) => Path.Combine(folder, score + ".bsrp");
    string PlainPathOf(long score) => Path.Combine(folder, score + ".bsor");

    public void Save(long score, BsrpFile file)
    {
        Directory.CreateDirectory(folder);
        byte[] bytes = file.Pack(small: false);
        lock (writing) Replace(PathOf(score), bytes);
        loose.Writer.TryWrite(score);
    }

    /// <summary>Keeps the recording as it is, for an attempt.</summary>
    public void SavePlain(long score, byte[] bsor)
    {
        Directory.CreateDirectory(folder);
        lock (writing) Replace(PlainPathOf(score), bsor);
    }

    /// <summary>Leaves only the recording of a score.</summary>
    public void MakePlain(long score)
    {
        lock (writing)
        {
            if (Bytes(score) is not { } file || BsrpFile.Read(file)[BsrpFile.Bsor] is not { } bsor) return;
            Replace(PlainPathOf(score), bsor);
            File.Delete(PathOf(score));
        }
    }

    static void Replace(string path, byte[] bytes)
    {
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, true);
    }

    public bool IsPlain(long score) => File.Exists(PlainPathOf(score));
    public bool Has(long score) => File.Exists(PathOf(score)) || IsPlain(score);

    public void Delete(long score)
    {
        if (!Directory.Exists(folder)) return;
        lock (writing) { File.Delete(PathOf(score)); File.Delete(PlainPathOf(score)); }
    }

    /// <summary>Bytes on the disk of each score with a recording.</summary>
    public Dictionary<long, long> Sizes()
    {
        var sizes = new Dictionary<long, long>();
        if (!Directory.Exists(folder)) return sizes;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.bs*r*"))
            if (file.Extension is ".bsrp" or ".bsor" && long.TryParse(Path.GetFileNameWithoutExtension(file.Name), out long score))
                try { sizes[score] = sizes.GetValueOrDefault(score) + file.Length; }
                catch (FileNotFoundException) { } // Packed or deleted meanwhile
        return sizes;
    }

    public long SizeOf(IEnumerable<long> scores) => scores.Sum(s => new[] { PathOf(s), PlainPathOf(s) }.Select(p => new FileInfo(p)).Sum(f => f.Exists ? f.Length : 0));

    public long FreeOnDisk()
    {
        Directory.CreateDirectory(folder);
        return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
    }

    static byte[]? Read(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    byte[]? Bytes(long score) => Read(PathOf(score));

    public BsrpFile? Load(long score) => Bytes(score) is { } file ? BsrpFile.Read(file) : Read(PlainPathOf(score)) is { } bsor ? new BsrpFile { [BsrpFile.Bsor] = bsor } : null;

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
            Replace(PathOf(score), small);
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
