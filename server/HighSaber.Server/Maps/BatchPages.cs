using System.Globalization;
using HighSaber.Server.Data;

namespace HighSaber.Server.Maps;

/// <summary>The monthly batches with their numbers and maps, for the website and the bot.</summary>
public sealed class BatchPages(Store store, TimeProvider time)
{
    long Began(DateTime month) => new DateTimeOffset(month, time.LocalTimeZone.GetUtcOffset(month)).ToUnixTimeSeconds();

    public List<MonthlyBatch> All() => store.MonthlyBatches(Began);
    /// <summary>When the next one begins.</summary>
    public long Next => RequestService.MonthOf(time, 1).ToUnixTimeSeconds();

    /// <summary>The batch with this number, or the newest. Null when there has been none.</summary>
    public (MonthlyBatch Batch, List<BatchSong> Songs)? Find(int? number = null)
    {
        var all = All();
        int at = number is { } n ? all.FindIndex(b => b.Number == n) : all.Count - 1;
        if (at < 0) return null;
        // What was approved while this PC was off at the beginning of a month is in the next one
        return (all[at], store.BatchSongs(all[at].From, all[at].Began));
    }

    public static string NameOf(MonthlyBatch batch) => DateTime.ParseExact(batch.Month, "yyyy-MM", CultureInfo.InvariantCulture).ToString("MMMM yyyy", CultureInfo.InvariantCulture);
    /// <summary>Whether none of it still waits to be rated.</summary>
    public static bool IsRated(List<BatchSong> songs) => songs.SelectMany(s => s.Difficulties).All(d => d.Map is { State: not ("pending" or "unrequested") });
}
