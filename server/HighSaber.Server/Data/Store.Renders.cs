namespace HighSaber.Server.Data;

// Videos of replays that players asked this server to make. Each counts against what their pp allow a month
public sealed partial class Store
{
    void MakeRenderTable() => Run("CREATE TABLE IF NOT EXISTS renders (player INTEGER NOT NULL, score INTEGER NOT NULL, at INTEGER NOT NULL)");

    /// <summary>Notes that a player had the server make a video of a score.</summary>
    public void AddRender(long player, long score) => Run("INSERT INTO renders (player, score, at) VALUES ($player, $score, $now)", ("$player", player), ("$score", score), ("$now", Now));

    /// <summary>How many videos a player had the server make since the start of this month (UTC).</summary>
    public int RendersThisMonth(long player)
    {
        var now = DateTime.UtcNow;
        long start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        return (int)(Number("SELECT COUNT(*) FROM renders WHERE player = $player AND at >= $start", ("$player", player), ("$start", start)) ?? 0);
    }
}
