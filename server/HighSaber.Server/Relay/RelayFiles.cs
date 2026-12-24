using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace HighSaber.Server.Relay;

public sealed record RelayFile(string Name, long Size, long Changed, bool Runs = false);
public sealed record Snapshot(string Id, long Size, byte[] Blocks);

/// <summary>What the other server may copy from this one: the database, the files of players and maps, the program, and the folders in also.</summary>
public sealed class RelayFiles(string data, string program, IReadOnlyDictionary<string, string>? also = null) : IDisposable
{
    public const int Block = 64 * 1024, HashSize = 16;
    public const string Program = "program", Data = "data";
    /// <summary>Maps that BeatSaver no longer has are kept, so nothing in there is ever deleted.</summary>
    public const string Maps = "maps";
    static readonly string[] folders = [Maps, "replays", "pictures", "events", "sabers", "avatars", "sites", "music", "clips"], single = ["secret.key", "links.json", "habits.json"];
    static readonly EnumerationOptions all = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    readonly Lock taking = new();
    readonly string temporary = Directory.CreateTempSubdirectory("highsaber-").FullName;
    SqliteConnection? watching;
    long seen = -1;
    Snapshot? last;

    public static List<RelayFile> List(string area, string root)
    {
        var files = new List<RelayFile>();
        void Add(FileInfo file)
        {
            string name = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            if (name.EndsWith(".tmp") || name.Contains(".tmp/")) return; // Still being written
            try { files.Add(new(name, file.Length, file.LastWriteTimeUtc.Ticks, !OperatingSystem.IsWindows() && file.UnixFileMode.HasFlag(UnixFileMode.UserExecute))); }
            catch (IOException) { } // Deleted meanwhile
        }
        if (area != Data)
        {
            foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", all)) Add(file);
            return files;
        }
        foreach (var folder in folders.Select(f => new DirectoryInfo(Path.Combine(root, f))).Where(f => f.Exists))
            foreach (var file in folder.EnumerateFiles("*", all)) Add(file);
        foreach (string name in single) if (new FileInfo(Path.Combine(root, name)) is { Exists: true } file) Add(file);
        return files;
    }

    /// <summary>One number for all files of the program, to see whether it changed.</summary>
    public static string Mark(IEnumerable<RelayFile> files) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', files.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => $"{f.Name} {f.Size} {f.Changed}")))));

    /// <summary>When a program was made (Unix seconds, in the file built.txt since version 0.1/2.7). 0 for older ones.</summary>
    public static long BuiltOf(string program) => File.Exists(Path.Combine(program, "built.txt")) && long.TryParse(File.ReadAllText(Path.Combine(program, "built.txt")).Trim(), out long at) ? at : 0;
    public long Built { get; } = BuiltOf(program);

    /// <summary>The folder of an area, or null when there is none.</summary>
    string? RootOf(string area) => area switch { Program => program, Data => data, _ => also != null && also.TryGetValue(area, out string? folder) && Directory.Exists(folder) ? folder : null };

    public bool Has(string area) => RootOf(area) != null;
    public List<RelayFile> List(string area) => List(area, RootOf(area) ?? throw new DirectoryNotFoundException(area));

    /// <summary>Null for anything the other server has no business with.</summary>
    public string? PathOf(string area, string name)
    {
        if (RootOf(area) is not { } root || Within(root, name) is not { } path || !File.Exists(path)) return null;
        // What the name really leads to
        name = Path.GetRelativePath(root, path).Replace('\\', '/');
        return area != Data || single.Contains(name) || folders.Any(f => name.StartsWith(f + "/", StringComparison.Ordinal)) ? path : null;
    }

    public static string? Within(string root, string name)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), path = Path.GetFullPath(Path.Combine(full, name));
        return path.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path : null;
    }

    /// <summary>The database as it is now. The same one again while nothing in it changes.</summary>
    public Snapshot Take()
    {
        lock (taking)
        {
            watching ??= Open(Path.Combine(data, "highsaber.db"));
            long now = Number(watching, "PRAGMA data_version");
            if (last != null && now == seen) return last;
            string id = Guid.NewGuid().ToString("N"), file = SnapshotPath(id);
            using (var copy = Open(file)) watching.BackupDatabase(copy);
            var taken = new Snapshot(id, new FileInfo(file).Length, HashesOf(file));
            if (last != null) File.Delete(SnapshotPath(last.Id));
            (last, seen) = (taken, now);
            return taken;
        }
    }

    string SnapshotPath(string id) => Path.Combine(temporary, id + ".db");

    /// <summary>These blocks of a snapshot, one after the other. Null when there is a newer one.</summary>
    public byte[]? Read(string id, IReadOnlyList<int> blocks)
    {
        lock (taking)
        {
            if (last?.Id != id || blocks.Any(b => b < 0 || (long)b * Block >= last.Size)) return null;
            using var file = File.OpenRead(SnapshotPath(id));
            using var read = new MemoryStream();
            byte[] buffer = new byte[Block];
            foreach (int block in blocks)
            {
                file.Position = (long)block * Block;
                read.Write(buffer, 0, file.ReadAtLeast(buffer, Block, false));
            }
            return read.ToArray();
        }
    }

    public static byte[] HashesOf(string path)
    {
        using var file = File.OpenRead(path);
        using var hashes = new MemoryStream();
        byte[] buffer = new byte[Block];
        for (int size; (size = file.ReadAtLeast(buffer, Block, false)) > 0;) hashes.Write(HashOf(buffer.AsSpan(0, size)));
        return hashes.ToArray();
    }

    public static byte[] HashOf(ReadOnlySpan<byte> block) => SHA256.HashData(block)[..HashSize];

    public static SqliteConnection Open(string file, bool write = true)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false, DefaultTimeout = 30, Mode = write ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();
        return connection;
    }

    public static long Number(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public void Dispose()
    {
        lock (taking)
        {
            watching?.Dispose();
            watching = null;
            try { Directory.Delete(temporary, true); }
            catch (IOException) { }
        }
    }
}
