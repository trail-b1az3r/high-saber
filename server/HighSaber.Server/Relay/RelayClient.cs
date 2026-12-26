using System.Net.Http.Json;

namespace HighSaber.Server.Relay;

/// <summary>Leads: that server answers players. Turn: grows each time the other one starts to lead, so the newer word counts. Built: when its program was made, to know which one is newer.</summary>
public sealed record RelayState(bool Leads, long Turn, long LastScore = 0, string Program = "", long Built = 0);

/// <summary>Asks the other server, and copies from it only what is different here.</summary>
public sealed class RelayClient(HttpClient http)
{
    const int BlocksAtOnce = 64;
    static readonly TimeSpan quick = TimeSpan.FromSeconds(4);

    /// <summary>Null when it doesn't answer.</summary>
    public async Task<RelayState?> StateAsync(CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(quick);
        try { return await http.GetFromJsonAsync<RelayState>("api/relay/state", limit.Token); }
        catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException || e is OperationCanceledException && !cancel.IsCancellationRequested) { return null; }
    }

    public async Task TellAsync(string what, long turn, CancellationToken cancel)
    {
        using var answer = await http.PostAsJsonAsync("api/relay/" + what, new { turn }, cancel);
        answer.EnsureSuccessStatusCode();
    }

    /// <summary>Writes the other database to a file, taking what is the same from an older copy. Returns the id of what it wrote, or null when that is still the known one.</summary>
    public async Task<string?> DatabaseAsync(string older, string to, string? known, CancellationToken cancel)
    {
        var there = await http.GetFromJsonAsync<Snapshot>("api/relay/database", cancel) ?? throw new HttpRequestException("No database.");
        if (there.Id == known) return null;
        byte[] here = File.Exists(older) ? RelayFiles.HashesOf(older) : [];
        int count = there.Blocks.Length / RelayFiles.HashSize;
        if (count != (there.Size + RelayFiles.Block - 1) / RelayFiles.Block) throw new HttpRequestException("The database came incomplete.");
        ReadOnlySpan<byte> Hash(byte[] of, int block) => of.AsSpan(block * RelayFiles.HashSize, RelayFiles.HashSize);
        var missing = Enumerable.Range(0, count).Where(b => (b + 1) * RelayFiles.HashSize > here.Length || !Hash(here, b).SequenceEqual(Hash(there.Blocks, b))).ToList();
        if (File.Exists(older)) File.Copy(older, to, true);
        await using var file = new FileStream(to, FileMode.OpenOrCreate, FileAccess.Write);
        file.SetLength(there.Size);
        foreach (var some in missing.Chunk(BlocksAtOnce))
        {
            using var answer = await http.PostAsJsonAsync("api/relay/database/" + there.Id, some, cancel);
            answer.EnsureSuccessStatusCode();
            byte[] bytes = await answer.Content.ReadAsByteArrayAsync(cancel);
            int at = 0;
            foreach (int block in some)
            {
                int size = (int)Math.Min(RelayFiles.Block, there.Size - (long)block * RelayFiles.Block);
                if (at + size > bytes.Length || !RelayFiles.HashOf(bytes.AsSpan(at, size)).AsSpan().SequenceEqual(Hash(there.Blocks, block))) throw new HttpRequestException("The database came damaged.");
                file.Position = (long)block * RelayFiles.Block;
                file.Write(bytes, at, size);
                at += size;
            }
        }
        file.Flush(true);
        return there.Id;
    }

    /// <summary>One of the folders in Relay:Also. False when the other server doesn't have it (yet): then this one stays as it is.</summary>
    public async Task<bool> AlsoAsync(string area, string root, CancellationToken cancel)
    {
        using (var there = await http.GetAsync("api/relay/files/" + area, HttpCompletionOption.ResponseHeadersRead, cancel))
            if (there.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
        await FilesAsync(area, root, null, cancel);
        return true;
    }

    /// <summary>Makes a folder the same as the other server's. With a finished folder, what is the same there is copied instead of downloaded.
    /// Maps come last, for as long as mapsFor says: there are gigabytes of them, and BeatSaver has most of them as well. False when some are still missing.</summary>
    public async Task<bool> FilesAsync(string area, string root, string? finished, CancellationToken cancel, TimeSpan? mapsFor = null)
    {
        var there = await http.GetFromJsonAsync<List<RelayFile>>("api/relay/files/" + area, cancel) ?? throw new HttpRequestException("No files.");
        Directory.CreateDirectory(root);
        var here = RelayFiles.List(area, root).ToDictionary(f => f.Name);
        var before = finished == null ? [] : RelayFiles.List(area, finished).ToDictionary(f => f.Name);
        static bool IsMap(string name) => name.StartsWith(RelayFiles.Maps + "/", StringComparison.Ordinal);
        bool maps = area == RelayFiles.Data, all = true;
        long mapsBegan = 0;
        foreach (var file in there.OrderBy(f => maps && IsMap(f.Name)))
        {
            if (maps && IsMap(file.Name))
            {
                // Either server may have downloaded the same map itself
                if (here.TryGetValue(file.Name, out var same) && same.Size == file.Size) continue;
                if (mapsBegan == 0) mapsBegan = System.Diagnostics.Stopwatch.GetTimestamp();
                if (System.Diagnostics.Stopwatch.GetElapsedTime(mapsBegan) > mapsFor) { all = false; break; }
            }
            if (here.TryGetValue(file.Name, out var mine) && (mine.Size, mine.Changed) == (file.Size, file.Changed)) continue;
            string path = RelayFiles.Within(root, file.Name) ?? throw new HttpRequestException("A file has a wrong name."), part = path + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (before.TryGetValue(file.Name, out var old) && (old.Size, old.Changed) == (file.Size, file.Changed)) File.Copy(Path.Combine(finished!, file.Name), part, true);
            else
            {
                using var answer = await http.GetAsync($"api/relay/file/{area}?name={Uri.EscapeDataString(file.Name)}", HttpCompletionOption.ResponseHeadersRead, cancel);
                if (answer.StatusCode == System.Net.HttpStatusCode.NotFound) continue; // Deleted meanwhile, or unreadable there
                // One broken map doesn't stop the rest; it is tried again next round
                if (!answer.IsSuccessStatusCode && maps && IsMap(file.Name)) { all = false; continue; }
                answer.EnsureSuccessStatusCode();
                await using var to = File.Create(part);
                await answer.Content.CopyToAsync(to, cancel);
                // Changed meanwhile: the next round gets it
                if (to.Length != file.Size) { to.Close(); File.Delete(part); continue; }
            }
            File.SetLastWriteTimeUtc(part, new DateTime(file.Changed, DateTimeKind.Utc));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(part, UnixFileMode.UserRead | UnixFileMode.UserWrite | (file.Runs ? UnixFileMode.UserExecute : 0));
            File.Move(part, path, true);
        }
        var names = there.Select(f => f.Name).ToHashSet();
        foreach (string gone in here.Keys.Where(n => !names.Contains(n) && (area != RelayFiles.Data || !IsMap(n) && n.Contains('/')))) File.Delete(Path.Combine(root, gone));
        return all;
    }
}
