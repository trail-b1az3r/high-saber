using HighSaber.Server.Bsrp;

namespace HighSaber.Server.Scores;

/// <summary>Stored recordings, one BSRP per score.</summary>
public sealed class ReplayFiles(string folder)
{
    string PathOf(long score) => Path.Combine(folder, score + ".bsrp");

    public void Save(long score, byte[] file)
    {
        Directory.CreateDirectory(folder);
        string temporary = PathOf(score) + ".tmp";
        File.WriteAllBytes(temporary, file);
        File.Move(temporary, PathOf(score), true);
    }

    public bool Has(long score) => File.Exists(PathOf(score));

    public void Delete(long score) => File.Delete(PathOf(score));

    public BsrpFile? Load(long score) => File.Exists(PathOf(score)) ? BsrpFile.Read(File.ReadAllBytes(PathOf(score))) : null;

    /// <summary>Half written files of a server that was stopped.</summary>
    public void DeleteLeftovers()
    {
        if (!Directory.Exists(folder)) return;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*.tmp").Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))) file.Delete();
    }
}
