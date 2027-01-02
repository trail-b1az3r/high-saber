namespace HighSaber.Server.Data;

// How many times each file of the mod was downloaded, from the page, a mod manager or the mod bringing itself up to date
public sealed partial class Store
{
    void MakeDownloadTables() => Run("CREATE TABLE IF NOT EXISTS downloads (name TEXT PRIMARY KEY, count INTEGER NOT NULL DEFAULT 0)");

    /// <summary>One more download of this file.</summary>
    public void CountDownload(string name) => Run("INSERT INTO downloads (name, count) VALUES ($name, 1) ON CONFLICT (name) DO UPDATE SET count = count + 1", ("$name", name));

    /// <summary>By file name. A file nobody downloaded isn't in it.</summary>
    public Dictionary<string, long> DownloadCounts() => List("SELECT name, count FROM downloads", r => (r.GetString(0), r.GetInt64(1))).ToDictionary(p => p.Item1, p => p.Item2);
}
