using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace HighSaber.Server.Coach;

/// <summary>A small picture to draw on, saved as PNG. Smooth lines and shapes, and plain capital letters, with nothing to install.</summary>
public sealed class Drawing
{
    // Five columns per sign, the lowest bit on top
    const string Signs = " %+-./0123456789:ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    const string Shapes =
        "0000000000 2313086462 08083E0808 0808080808 0060600000 2010080402 3E5149453E 00427F4000 4261514946 2141454B31 1814127F10 " +
        "2745454539 3C4A494930 0171090503 3649494936 064949291E 0036360000 7E1111117E 7F49494936 3E41414122 7F4141221C 7F49494941 " +
        "7F09090901 3E4149497A 7F0808087F 00417F4100 2040413F01 7F08142241 7F40404040 7F020C027F 7F0408107F 3E4141413E 7F09090906 " +
        "3E4151215E 7F09192946 4649494931 01017F0101 3F4040403F 1F2040201F 3F4038403F 6314081463 0708700807 6151494543";

    readonly byte[] pixels;
    public int Width { get; }
    public int Height { get; }

    public Drawing(int width, int height, int background)
    {
        (Width, Height, pixels) = (width, height, new byte[width * height * 3]);
        for (int i = 0; i < width * height; i++) Mix(i % width, i / width, background, 1);
    }

    void Mix(int x, int y, int color, double share)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height || share <= 0) return;
        int at = (y * Width + x) * 3;
        for (int i = 0; i < 3; i++) pixels[at + i] = (byte)Math.Round(pixels[at + i] + (((color >> (16 - 8 * i)) & 255) - pixels[at + i]) * Math.Min(1, share));
    }

    /// <summary>Fills what lies within <paramref name="distance"/> below zero, with a soft edge.</summary>
    void Fill(double left, double top, double right, double bottom, int color, Func<double, double, double> distance)
    {
        // A replay can hold any number: only what is on the picture is visited
        int x0 = (int)Math.Clamp(left - 1, 0, Width), x1 = (int)Math.Clamp(right + 2, 0, Width), y0 = (int)Math.Clamp(top - 1, 0, Height), y1 = (int)Math.Clamp(bottom + 2, 0, Height);
        for (int y = y0; y < y1; y++) for (int x = x0; x < x1; x++) Mix(x, y, color, 0.5 - distance(x + 0.5, y + 0.5));
    }

    public void Box(double x, double y, double width, double height, int color) => Fill(x, y, x + width, y + height, color,
        (px, py) => Math.Max(Math.Max(x - px, px - x - width), Math.Max(y - py, py - y - height)));

    public void Dot(double x, double y, double radius, int color) =>
        Fill(x - radius, y - radius, x + radius, y + radius, color, (px, py) => Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y)) - radius);

    public void Line(double x0, double y0, double x1, double y1, double thickness, int color)
    {
        double dx = x1 - x0, dy = y1 - y0, length = dx * dx + dy * dy, half = thickness / 2;
        Fill(Math.Min(x0, x1) - half, Math.Min(y0, y1) - half, Math.Max(x0, x1) + half, Math.Max(y0, y1) + half, color, (px, py) =>
        {
            double t = length > 0 ? Math.Clamp(((px - x0) * dx + (py - y0) * dy) / length, 0, 1) : 0, ox = px - x0 - t * dx, oy = py - y0 - t * dy;
            return Math.Sqrt(ox * ox + oy * oy) - half;
        });
    }

    /// <summary>A line whose end points where it goes.</summary>
    public void Arrow(double x0, double y0, double x1, double y1, double thickness, double head, int color)
    {
        Line(x0, y0, x1, y1, thickness, color);
        double angle = Math.Atan2(y1 - y0, x1 - x0);
        foreach (double side in new[] { 2.5, -2.5 }) Line(x1, y1, x1 + Math.Cos(angle + side) * head, y1 + Math.Sin(angle + side) * head, thickness, color);
    }

    public static int TextWidth(string text, int size) => text.Length * 6 * size - size;

    public void Text(double x, double y, string text, int size, int color)
    {
        foreach (char c in text.ToUpperInvariant())
        {
            int sign = Math.Max(0, Signs.IndexOf(c));
            for (int column = 0; column < 5; column++)
            {
                int bits = Convert.ToInt32(Shapes.Substring(sign * 11 + column * 2, 2), 16);
                for (int row = 0; row < 7; row++) if ((bits >> row & 1) != 0) Box((int)x + column * size, (int)y + row * size, size, size, color);
            }
            x += 6 * size;
        }
    }

    public byte[] Png()
    {
        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        void Part(string name, ReadOnlySpan<byte> data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            file.Write(number);
            byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
            file.Write(body);
            uint sum = uint.MaxValue;
            foreach (byte b in body)
            {
                sum ^= b;
                for (int i = 0; i < 8; i++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~sum);
            file.Write(number);
        }
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        // 8 bits for each of red, green and blue
        (header[8], header[9]) = (8, 2);
        Part("IHDR", header);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, true))
            for (int y = 0; y < Height; y++) { zip.WriteByte(0); zip.Write(pixels, y * Width * 3, Width * 3); }
        Part("IDAT", packed.ToArray());
        Part("IEND", []);
        return file.ToArray();
    }
}
