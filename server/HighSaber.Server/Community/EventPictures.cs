using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using HighSaber.Server.Bsrp;
using HighSaber.Server.Data;
using StbImageSharp;

namespace HighSaber.Server.Community;

/// <summary>One picture for an event: the covers of its hardest maps, cropped and put together. Kept on disk until the covers change.</summary>
public sealed class EventPictures(Events events, HttpClient http, string folder, string chosen, ILogger<EventPictures> log)
{
    public const int Size = 256, Most = 6;
    const int Seam = 4, Corner = 24, LargestSide = 4096, LargestFile = 8 * 1024 * 1024;
    static readonly TimeSpan Again = TimeSpan.FromMinutes(10);

    readonly SemaphoreSlim one = new(1);
    /// <summary>Pictures that lack a cover which couldn't be fetched, so a slow download server isn't asked for every headset.</summary>
    readonly Dictionary<string, (DateTime At, byte[]? Png)> unfinished = [];

    /// <summary>The PNG that comes with the event, or its covers with round corners. Null when no cover can be had.</summary>
    public async Task<byte[]?> OfAsync(EventPlan plan, CancellationToken cancel)
    {
        if (plan.Picture is { Length: > 0 } picked)
        {
            string own = Path.Combine(chosen, Path.GetFileName(picked));
            if (File.Exists(own)) return await File.ReadAllBytesAsync(own, cancel);
            log.LogWarning("The picture {File} of an event is missing", own);
        }
        string[] covers = [.. events.MapsOf(plan).OrderByDescending(m => m.Stars).DistinctBy(m => m.Hash).Select(m => m.Song.Cover).Where(c => c.StartsWith("https://", StringComparison.Ordinal))];
        if (covers.Length == 0) return null;
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', covers))))[..24], file = Path.Combine(folder, key + ".png");
        await one.WaitAsync(cancel);
        try
        {
            if (File.Exists(file)) return await File.ReadAllBytesAsync(file, cancel);
            if (unfinished.TryGetValue(key, out var before) && DateTime.UtcNow - before.At < Again) return before.Png;
            List<ImageResult> pictures = [];
            bool whole = true;
            // The next hardest one stands in for a cover that can't be had
            foreach (string cover in covers)
            {
                if (pictures.Count == Most) break;
                if (await FetchAsync(cover, cancel) is { } picture) pictures.Add(picture); else whole = false;
            }
            byte[]? png = pictures.Count == 0 ? null : Png(Join(pictures), Size, Size);
            if (!whole || png == null) unfinished[key] = (DateTime.UtcNow, png);
            else
            {
                Directory.CreateDirectory(folder);
                await File.WriteAllBytesAsync(file + ".tmp", png, cancel);
                File.Move(file + ".tmp", file, true);
            }
            return png;
        }
        finally { one.Release(); }
    }

    async Task<ImageResult?> FetchAsync(string url, CancellationToken cancel)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(LargestFile, limit.Token);
            byte[] bytes = await response.Content.ReadAsByteArrayAsync(limit.Token);
            if (ImageInfo.FromStream(new MemoryStream(bytes)) is not { } info || info.Width is < 1 or > LargestSide || info.Height is < 1 or > LargestSide) return null;
            return ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception e) when (!cancel.IsCancellationRequested)
        {
            // Whatever is wrong with one cover, the others still make a picture
            log.LogWarning("The cover {Url} can't be used for an event's picture: {Why}", url, e.Message);
            return null;
        }
    }

    /// <summary>Up to 3 stand side by side. More make two rows, the hardest on top.</summary>
    public static byte[] Join(IReadOnlyList<ImageResult> pictures)
    {
        var all = new byte[Size * Size * 4];
        int top = pictures.Count <= 3 ? pictures.Count : pictures.Count / 2, rows = pictures.Count <= 3 ? 1 : 2;
        for (int i = 0; i < pictures.Count; i++)
        {
            int row = i < top ? 0 : 1, columns = row == 0 ? top : pictures.Count - top, column = row == 0 ? i : i - top;
            int left = Start(column, columns), right = Start(column + 1, columns) - (column + 1 < columns ? Seam : 0);
            int upper = Start(row, rows), lower = Start(row + 1, rows) - (row + 1 < rows ? Seam : 0);
            Crop(pictures[i], all, Size, left, upper, right - left, lower - upper);
        }
        for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
        {
            int at = (y * Size + x) * 4;
            // The seams, and what a cover leaves see-through
            if (all[at + 3] < 255)
            {
                int cover = all[at + 3];
                for (int c = 0; c < 3; c++) all[at + c] = (byte)((all[at + c] * cover + Dark[c] * (255 - cover)) / 255);
            }
            double dx = Math.Max(0, Math.Max(Corner - (x + .5), x + .5 - (Size - Corner))), dy = Math.Max(0, Math.Max(Corner - (y + .5), y + .5 - (Size - Corner)));
            all[at + 3] = (byte)(255 * Math.Clamp(Corner + .5 - Math.Sqrt(dx * dx + dy * dy), 0, 1));
        }
        return all;
    }

    static ReadOnlySpan<byte> Dark => [16, 9, 26];
    static int Start(int part, int parts) => (Size + Seam) * part / parts - (part == parts ? Seam : 0);

    /// <summary>The middle of a picture, this many pixels wide and high.</summary>
    public static byte[] Square(ImageResult from, int side)
    {
        var to = new byte[side * side * 4];
        Crop(from, to, side, 0, 0, side, side);
        return to;
    }

    /// <summary>The middle of a picture, as large as fits, made smaller by averaging.</summary>
    static void Crop(ImageResult from, byte[] to, int across, int left, int top, int width, int height)
    {
        double scale = Math.Min((double)from.Width / width, (double)from.Height / height), startX = (from.Width - width * scale) / 2, startY = (from.Height - height * scale) / 2;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            int x0 = Math.Clamp((int)(startX + x * scale), 0, from.Width - 1), x1 = Math.Clamp((int)Math.Ceiling(startX + (x + 1) * scale), x0 + 1, from.Width);
            int y0 = Math.Clamp((int)(startY + y * scale), 0, from.Height - 1), y1 = Math.Clamp((int)Math.Ceiling(startY + (y + 1) * scale), y0 + 1, from.Height);
            int r = 0, g = 0, b = 0, a = 0, count = (x1 - x0) * (y1 - y0);
            for (int v = y0; v < y1; v++) for (int u = x0; u < x1; u++)
            {
                int at = (v * from.Width + u) * 4;
                r += from.Data[at]; g += from.Data[at + 1]; b += from.Data[at + 2]; a += from.Data[at + 3];
            }
            int into = ((top + y) * across + left + x) * 4;
            to[into] = (byte)(r / count); to[into + 1] = (byte)(g / count); to[into + 2] = (byte)(b / count); to[into + 3] = (byte)(a / count);
        }
    }

    public static byte[] Png(byte[] pixels, int width, int height)
    {
        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        void Chunk(string name, ReadOnlySpan<byte> data)
        {
            byte[] named = [.. Encoding.ASCII.GetBytes(name), .. data];
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            png.Write(named);
            BinaryPrimitives.WriteUInt32BigEndian(number, BsrpFile.Crc32(named));
            png.Write(number);
        }
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        head[8] = 8; head[9] = 6;
        Chunk("IHDR", head);
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, true))
            for (int y = 0; y < height; y++) { zlib.WriteByte(0); zlib.Write(pixels, y * width * 4, width * 4); }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return png.ToArray();
    }
}
