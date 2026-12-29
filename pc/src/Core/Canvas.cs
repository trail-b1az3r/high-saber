// A small anti-aliased rasteriser: what the mod draws itself (quest/src/core/draw.cpp), as RGBA rows from the top.
// The game turns the rows into a Texture2D; nothing is encoded.
using System;
using System.Collections.Generic;

namespace HighSaber.PC.Server {
    public struct Pt {
        public double X, Y;
        public Pt(double x, double y) { X = x; Y = y; }
    }

    public struct Col {
        public float R, G, B, A;
        public Col(float r, float g, float b, float a = 1) { R = r; G = g; B = b; A = a; }
    }

    public class Canvas {
        public readonly int Width, Height;
        private readonly double scale;
        /// Top row first, 4 bytes a pixel: red, green, blue, alpha
        public readonly byte[] Pixels;

        /// Everything is given in width × height, and drawn `scale` times as large
        public Canvas(int width, int height, double scale) {
            Width = (int)(width * scale);
            Height = (int)(height * scale);
            this.scale = scale;
            Pixels = new byte[(long)Width * Height * 4];
        }

        /// A picture that is already there, at scale 1
        public Canvas(int width, int height, byte[] pixels) {
            Width = width;
            Height = height;
            scale = 1;
            Pixels = pixels;
        }

        /// The rows bottom first, as Unity's Texture2D.LoadRawTextureData wants them
        public byte[] BottomUpPixels() {
            var flipped = new byte[Pixels.Length];
            int row = Width * 4;
            for (int y = 0; y < Height; y++) Buffer.BlockCopy(Pixels, y * row, flipped, (Height - 1 - y) * row, row);
            return flipped;
        }

        private void Blend(int x, int y, Col c, double cover) {
            double a = c.A * Math.Max(0, Math.Min(1, cover));
            if (a <= 0 || x < 0 || y < 0 || x >= Width || y >= Height) return;
            int i = (y * Width + x) * 4;
            double under = Pixels[i + 3] / 255.0, all = a + under * (1 - a);
            float[] parts = { c.R, c.G, c.B };
            for (int k = 0; k < 3; k++)
                Pixels[i + k] = (byte)Math.Round((parts[k] * a + Pixels[i + k] / 255.0 * under * (1 - a)) / all * 255, MidpointRounding.AwayFromZero);
            Pixels[i + 3] = (byte)Math.Round(all * 255, MidpointRounding.AwayFromZero);
        }

        /// By the even-odd rule
        public void Fill(IList<Pt> corners, Col color) {
            const int lines = 5;
            var cover = new double[Width];
            var cuts = new List<double>();
            for (int y = 0; y < Height; y++) {
                Array.Clear(cover, 0, cover.Length);
                for (int line = 0; line < lines; line++) {
                    double at = y + (line + 0.5) / lines;
                    cuts.Clear();
                    for (int i = 0; i < corners.Count; i++) {
                        var a = corners[i];
                        var b = corners[(i + 1) % corners.Count];
                        a.Y *= scale;
                        b.Y *= scale;
                        if ((a.Y <= at) != (b.Y <= at)) cuts.Add((a.X + (b.X - a.X) * (at - a.Y) / (b.Y - a.Y)) * scale);
                    }
                    cuts.Sort();
                    for (int i = 0; i + 1 < cuts.Count; i += 2) {
                        double from = Math.Max(0, Math.Min(Width, cuts[i])), to = Math.Max(0, Math.Min(Width, cuts[i + 1]));
                        for (int x = (int)from; x < Width && x < to; x++) cover[x] += (Math.Min(to, x + 1.0) - Math.Max(from, x)) / lines;
                    }
                }
                for (int x = 0; x < Width; x++) if (cover[x] > 0) Blend(x, y, color, cover[x]);
            }
        }

        /// A stroke of `lineWidth` along the points. The most any part covers a pixel, so corners aren't drawn twice.
        public void Line(IList<Pt> points, double lineWidth, Col color, bool closed = false) {
            var cover = new float[Width * Height];
            double half = lineWidth * scale / 2;
            int segments = points.Count - (closed ? 0 : 1);
            for (int i = 0; i < segments; i++) {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                a.X *= scale; a.Y *= scale; b.X *= scale; b.Y *= scale;
                double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
                int left = Math.Max(0, (int)(Math.Min(a.X, b.X) - half - 1)), right = Math.Min(Width - 1, (int)(Math.Max(a.X, b.X) + half + 1));
                int top = Math.Max(0, (int)(Math.Min(a.Y, b.Y) - half - 1)), bottom = Math.Min(Height - 1, (int)(Math.Max(a.Y, b.Y) + half + 1));
                for (int y = top; y <= bottom; y++)
                    for (int x = left; x <= right; x++) {
                        double px = x + 0.5 - a.X, py = y + 0.5 - a.Y;
                        double along = length > 0 ? Math.Max(0, Math.Min(1, (px * dx + py * dy) / length)) : 0;
                        int at = y * Width + x;
                        cover[at] = Math.Max(cover[at], (float)(half + 0.5 - Math.Sqrt(Sq(px - along * dx) + Sq(py - along * dy))));
                    }
            }
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++) {
                    float c = cover[y * Width + x];
                    if (c > 0) Blend(x, y, color, c);
                }
        }

        private static double Sq(double v) => v * v;

        public void Disc(Pt middle, double radius, Col color) => Line(new[] { middle, middle }, radius * 2, color);

        /// Clockwise from the top. `part` 1 is the whole circle
        public void Ring(Pt middle, double radius, double ringWidth, double part, Col color) {
            if (part <= 0) return;
            const double turn = 2 * Math.PI;
            int steps = Math.Max(2, (int)(160 * Math.Min(1.0, part)));
            var around = new List<Pt>();
            for (int i = 0; i <= steps; i++) {
                double angle = turn * Math.Min(1.0, part) * i / steps;
                around.Add(new Pt(middle.X + Math.Sin(angle) * radius, middle.Y - Math.Cos(angle) * radius));
            }
            Line(around, ringWidth, color);
        }
    }
}
