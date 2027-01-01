// The pictures the mod makes itself, as quest/src/core/draw.cpp: the skill pentagram, the map's triangle, the accuracy over a
// song, the shapes of posts and prestige, the spinner, the small glyphs of the buttons, and the first picture of a GIF.
using System;
using System.Collections.Generic;

namespace HighSaber.PC.Server {
    public class AccuracyChartResult {
        public Canvas Canvas;
        /// The accuracy at the bottom. The top is 100%
        public double Low;
        /// How long the run was, in seconds
        public double End;
    }

    /// What the chart shows at one place
    public class ChartMoment {
        /// In seconds. The accuracy is known for whole ones
        public int Time;
        /// The accuracy so far. 0 before the first note
        public double Accuracy;
        /// All mistakes until then
        public int Mistakes;
        /// Those that are marked right there
        public int Misses, BadCuts, Bombs;
    }

    public static class Draw {
        private const double Turn = 2 * Math.PI;
        public const int StarWidth = 420, StarHeight = 376, ChartWidth = 700, ChartHeight = 200;

        /// Blue, pink, cyan, green, red: the colours of Accuracy, Pass, Stamina, Reading and Tech
        public static readonly Col[] SkillColors = {
            new Col(1, 0.302f, 1), new Col(0.549f, 1, 1), new Col(1, 0.706f, 0.329f), new Col(0.435f, 0.89f, 0.604f), new Col(1, 0.361f, 0.541f),
        };

        private static readonly Col White = new Col(1, 1, 1);

        private static Pt At(Pt middle, double angle, double size) => new Pt(middle.X + Math.Sin(angle) * size, middle.Y - Math.Cos(angle) * size);

        /// Prestige 0 is a circle. Then a shape with one more corner each time, and from 6 on stars.
        private static void Prestige(Canvas canvas, int prestige, Pt middle, double size, Col fill, Col edge) {
            if (prestige <= 0) {
                canvas.Disc(middle, size * 0.7, fill);
                canvas.Ring(middle, size * 0.7, 1.5, 1, edge);
                return;
            }
            prestige = Math.Min(prestige, 50);
            bool star = prestige >= 6;
            int corners = star ? prestige - 2 : prestige + 2, points = corners * (star ? 2 : 1);
            var shape = new List<Pt>();
            // A square stands on its side, everything else on a point
            for (int i = 0; i < points; i++) shape.Add(At(middle, (prestige == 2 ? Turn / 8 : 0) + i * Turn / points, star && i % 2 == 1 ? size * 0.5 : size));
            canvas.Fill(shape, fill);
            canvas.Line(shape, 1.5, edge, true);
        }

        /// The pentagram, drawn like skillStar in the website's progress.js
        public static Canvas SkillStar(Profile profile) {
            var canvas = new Canvas(StarWidth, StarHeight, 1.6);
            var middle = new Pt(210, 190);
            const double ring = 132, tip = 116;
            double inner = tip * 0.382, step = Turn / 5;
            // 20% is the typical mix and reaches half way out
            Func<int, double> reach = i => inner + (tip - inner) * Math.Max(0, Math.Min(1, profile.Skills[i].Share / 0.4));
            Func<Func<int, double>, List<Pt>> star = size => {
                var shape = new List<Pt>();
                for (int i = 0; i < 5; i++) {
                    shape.Add(At(middle, i * step, size(i)));
                    shape.Add(At(middle, (i + 0.5) * step, inner));
                }
                return shape;
            };
            canvas.Disc(middle, ring, new Col(0, 0, 0, 0.2f));
            canvas.Ring(middle, ring, 7, 1, new Col(0.165f, 0.11f, 0.227f));
            if (profile.Needed > 0) canvas.Ring(middle, ring, 7, (double)profile.Into / profile.Needed, new Col(1, 0.482f, 1));
            canvas.Line(star(_ => tip), 1.2, new Col(1, 1, 1, 0.33f), true);
            var shapePoints = star(reach);
            canvas.Fill(shapePoints, new Col(1, 0.122f, 1, 0.3f));
            canvas.Line(shapePoints, 1.8, White, true);
            for (int i = 0; i < 5; i++) {
                var at = At(middle, i * step, reach(i));
                var c = SkillColors[i];
                canvas.Disc(at, 7, new Col(0.106f, 0.071f, 0.149f));
                canvas.Disc(at, 5, c);
            }
            Prestige(canvas, profile.Prestige, middle, 25, new Col(0.725f, 0.227f, 1), White);
            return canvas;
        }

        /// The shape in the middle of the pentagram, on its own
        public static Canvas PrestigeShape(int prestige) {
            var canvas = new Canvas(54, 54, 3);
            Prestige(canvas, prestige, new Pt(27, prestige == 1 ? 31.0 : 27.0), 25, new Col(0.725f, 0.227f, 1), White);
            return canvas;
        }

        /// How much of a map is tech (top left), accuracy (top right) and passing (bottom), like BeatLeader's skill triangle
        public static Canvas MapTriangle(Stars stars) {
            // BeatLeader's triangle ends at 15 stars too
            const double most = 15, tip = 100, step = Turn / 3;
            var canvas = new Canvas(200, 180, 1.6);
            var middle = new Pt(100, 65);
            // Tech, accuracy and pass, clockwise from the top left
            double[] values = { stars.Tech, stars.Acc, stars.Pass };
            int[] colors = { 4, 0, 1 };
            Func<int, double, Pt> corner = (i, part) => At(middle, (i - 0.5) * step, tip * part);
            Func<Func<int, double>, List<Pt>> all = part => new List<Pt> { corner(0, part(0)), corner(1, part(1)), corner(2, part(2)) };
            // Small ones stay visible
            Func<int, double> reach = i => 0.06 + 0.94 * Math.Max(0, Math.Min(1, values[i] / most));
            canvas.Fill(all(_ => 1.0), new Col(1, 1, 1, 0.07f));
            foreach (double part in new[] { 0.5, 1.0 }) canvas.Line(all(_ => part), part < 1 ? 1 : 2, new Col(1, 1, 1, part < 1 ? 0.2f : 0.5f), true);
            for (int i = 0; i < 3; i++) canvas.Line(new[] { middle, corner(i, 1) }, 1, new Col(1, 1, 1, 0.2f));
            var shape = all(reach);
            canvas.Fill(shape, new Col(1, 0.122f, 1, 0.45f));
            canvas.Line(shape, 2.5, new Col(1, 1, 1), true);
            for (int i = 0; i < 3; i++) {
                var c = SkillColors[colors[i]];
                canvas.Disc(corner(i, reach(i)), 5, c);
            }
            return canvas;
        }

        /// A white picture for a button, by its name: clan, runs, link, ask, done, rise, fall, lock, chains, disc or rim
        public static Canvas Glyph(string name) {
            var canvas = new Canvas(64, 64, 2);
            var white = White;
            switch (name) {
                case "disc": canvas.Disc(new Pt(32, 32), 31, white); break;
                case "rim": canvas.Ring(new Pt(32, 32), 30, 3, 1, white); break;
                case "clan":
                    // A flag on its pole
                    canvas.Line(new[] { new Pt(14, 7), new Pt(14, 57) }, 5, white);
                    canvas.Fill(new[] { new Pt(16, 9), new Pt(54, 9), new Pt(44, 22), new Pt(54, 35), new Pt(16, 35) }, white);
                    break;
                case "runs":
                    // Two sabers crossed
                    foreach (double side in new[] { -1.0, 1.0 }) {
                        canvas.Line(new[] { new Pt(32 + side * 25, 7), new Pt(32 - side * 11, 43) }, 4, white);
                        canvas.Line(new[] { new Pt(32 - side * 16, 48), new Pt(32 - side * 24, 56) }, 7, white);
                    }
                    break;
                case "link":
                    // A page that opens elsewhere
                    canvas.Line(new[] { new Pt(28, 14), new Pt(12, 14), new Pt(12, 52), new Pt(50, 52), new Pt(50, 36) }, 6, white);
                    canvas.Line(new[] { new Pt(28, 36), new Pt(52, 12) }, 6, white);
                    canvas.Line(new[] { new Pt(37, 10), new Pt(54, 10), new Pt(54, 27) }, 6, white);
                    break;
                case "ask":
                    // A star with a plus: this map wants to be ranked
                    var star = new List<Pt>();
                    for (int i = 0; i < 10; i++) star.Add(At(new Pt(28, 30), i * Turn / 10, i % 2 == 1 ? 11 : 25));
                    canvas.Fill(star, white);
                    canvas.Line(star, 4, white, true);
                    canvas.Line(new[] { new Pt(50, 41), new Pt(50, 59) }, 5, white);
                    canvas.Line(new[] { new Pt(41, 50), new Pt(59, 50) }, 5, white);
                    break;
                case "rise": canvas.Fill(new[] { new Pt(32, 10), new Pt(59, 52), new Pt(5, 52) }, white); break;
                case "fall": canvas.Fill(new[] { new Pt(32, 54), new Pt(59, 12), new Pt(5, 12) }, white); break;
                case "done":
                    canvas.Line(new[] { new Pt(10, 34), new Pt(26, 50), new Pt(55, 15) }, 9, white);
                    break;
                case "lock":
                case "chains":
                    DrawLock(canvas, name == "chains");
                    break;
            }
            return canvas;
        }

        private static void DrawLock(Canvas canvas, bool chained) {
            var white = White;
            Action<double> lockShape = size => {
                Func<double, double, Pt> at = (x, y) => new Pt(32 + (x - 32) * size, 32 + (y - 32) * size);
                var bow = new List<Pt> { at(20, 32) };
                for (int i = 0; i <= 12; i++) bow.Add(At(at(32, 20), Turn * (i / 24.0 - 0.25), 12 * size));
                bow.Add(at(44, 32));
                canvas.Line(bow, 6 * size, white);
                var body = new List<Pt> { at(15, 32), at(49, 32), at(49, 56), at(15, 56) };
                canvas.Fill(body, white);
                canvas.Line(body, 5 * size, white, true);
            };
            lockShape(chained ? 0.9 : 1);
            if (!chained) {
                var hole = new Col(0, 0, 0, 1);
                canvas.Disc(new Pt(32, 42), 4, hole);
                canvas.Line(new[] { new Pt(32, 43), new Pt(32, 50) }, 4, hole);
                return;
            }
            // Two chains over it: links from the front and from their edge in turn, with a dark rim to stand out from the lock
            foreach (double side in new[] { -1.0, 1.0 }) {
                double length = Math.Sqrt(54.0 * 54.0 + 40.0 * 40.0), dx = side * 54 / length, dy = 40 / length;
                Func<double, double, Pt> at = (along, across) => new Pt(32 + dx * along - dy * across, 34 + dy * along + dx * across);
                Action<double, double, Col> link = (middle, width, color) => {
                    var ring = new List<Pt>();
                    for (int i = 0; i < 24; i++) {
                        double angle = Turn * i / 24;
                        ring.Add(at(middle + (Math.Sin(angle) > 0 ? 3 : -3) + Math.Sin(angle) * 4.5, Math.Cos(angle) * 4.5));
                    }
                    canvas.Line(ring, width, color, true);
                };
                var rim = new Col(0.1f, 0.04f, 0.14f);
                var steel = new Col(1, 0.55f, 0.48f);
                foreach (double middle in new[] { -24.0, 0.0, 24.0 }) link(middle, 7.5, rim);
                foreach (double middle in new[] { -12.0, 12.0 }) canvas.Line(new[] { at(middle - 7, 0), at(middle + 7, 0) }, 7.5, rim);
                foreach (double middle in new[] { -24.0, 0.0, 24.0 }) link(middle, 3.2, steel);
                foreach (double middle in new[] { -12.0, 12.0 }) canvas.Line(new[] { at(middle - 7, 0), at(middle + 7, 0) }, 3.8, steel);
            }
        }

        /// Room beside the line of the chart, so its ends aren't cut off
        private const double ChartSide = 3;

        /// Nothing to show before the first note
        private static int FirstNote(List<double> graph) {
            int first = 0;
            while (first < graph.Count && !(graph[first] > 0 && graph[first] < 1)) first++;
            return first == graph.Count || first == 0 ? 0 : first - 1;
        }

        /// `part` of the way from the left edge of the chart to the right one. Null when there is no chart
        public static ChartMoment MomentAt(PlayedRun run, double part) {
            var graph = run.Graph;
            if (graph.Count < 2 || graph.FindIndex(1, v => v > 0) < 0) return null;
            double end = graph.Count - 1, way = (part * ChartWidth - ChartSide) / (ChartWidth - 2 * ChartSide);
            int second = (int)Math.Round(Math.Max(0, Math.Min(1, way)) * end, MidpointRounding.AwayFromZero), first = FirstNote(graph);
            var moment = new ChartMoment { Time = second };
            // A second without a value has the one before it
            for (int i = second; i >= first && moment.Accuracy <= 0; i--) moment.Accuracy = graph[i];
            // On a long song a mark is wider than a second, and hard to point at exactly
            double near = Math.Max(0.75, end / 100);
            foreach (var m in run.Mistakes) {
                double away = Math.Max(0, Math.Min(end, m.Time)) - second;
                if (away <= near) moment.Mistakes++;
                if (Math.Abs(away) > near) continue;
                if (m.Kind == "bad") moment.BadCuts++;
                else if (m.Kind == "bomb") moment.Bombs++;
                else moment.Misses++;
            }
            return moment;
        }

        /// The accuracy so far, drawn like accuracyGraph in the website's app.js. Null when there is nothing to show.
        public static AccuracyChartResult AccuracyChart(PlayedRun run) {
            var graph = run.Graph;
            if (graph.Count < 2) return null;
            var values = new List<double>();
            for (int i = 1; i < graph.Count; i++) if (graph[i] > 0) values.Add(graph[i]);
            if (values.Count == 0) return null;
            // The first notes jump about, and would squash the rest
            int skip = Math.Min(10, values.Count / 4);
            double least = 0.99;
            for (int i = skip; i < values.Count; i++) least = Math.Min(least, values[i]);
            double low = Math.Max(0.0, Math.Floor((least - 0.01) * 50) / 50), end = graph.Count - 1;
            int first = FirstNote(graph);
            double begins = values[0];
            const double top = 4, floor = ChartHeight - 4;
            Func<double, double> x = t => ChartSide + Math.Max(0, Math.Min(1, t / end)) * (ChartWidth - 2 * ChartSide);
            Func<double, double> y = v => top + (1 - (Math.Max(low, Math.Min(1, v)) - low) / (1 - low)) * (floor - top);
            var canvas = new Canvas(ChartWidth, ChartHeight, 1.5);
            foreach (double part in new[] { 0.0, 0.5, 1.0 }) {
                double at = y(low + (1 - low) * part);
                canvas.Line(new[] { new Pt(0, at), new Pt(ChartWidth, at) }, 1.5, new Col(0.247f, 0.169f, 0.333f));
            }
            foreach (var m in run.Mistakes) {
                var color = m.Kind == "bad" ? new Col(1, 0.843f, 0.416f) : m.Kind == "bomb" ? new Col(0.561f, 0.78f, 1) : new Col(1, 0.545f, 0.478f);
                canvas.Line(new[] { new Pt(x(m.Time), floor - 20), new Pt(x(m.Time), floor) }, 2.5, color);
            }
            var line = new List<Pt>();
            for (int i = first; i < graph.Count; i++) line.Add(new Pt(x(i), y(graph[i] > 0 ? graph[i] : begins)));
            canvas.Line(line, 4, new Col(1, 0.302f, 1));
            return new AccuracyChartResult { Canvas = canvas, Low = low, End = end };
        }

        /// The picture of a post: the first has a triangle, and each one after it a side more. After the hexagon come stars, with a point more each.
        public static Canvas PostShape(int number) {
            const int size = 64;
            var canvas = new Canvas(size, size, 3);
            var middle = new Pt(size / 2.0, size / 2.0);
            int points = 2 + Math.Max(1, Math.Min(48, number));
            bool star = points > 6;
            var c = SkillColors[(Math.Max(0, number - 1)) % SkillColors.Length];
            // A dark tile with round corners, so a shape stands out on any background
            var tile = new List<Pt>();
            for (int corner = 0; corner < 4; corner++)
                for (int i = 0; i <= 8; i++) {
                    double angle = Turn / 4 * (corner + i / 8.0), reach = size / 2.0 - 7;
                    tile.Add(new Pt(middle.X + (corner < 2 ? reach : -reach) + Math.Sin(angle) * 6.5,
                        middle.Y + (corner == 1 || corner == 2 ? reach : -reach) - Math.Cos(angle) * 6.5));
                }
            canvas.Fill(tile, new Col(c.R * 0.2f + 0.04f, c.G * 0.2f + 0.02f, c.B * 0.2f + 0.05f));
            Func<double, List<Pt>> shape = reach => {
                var corners = new List<Pt>();
                int all = points * (star ? 2 : 1);
                // A triangle's middle is lower than the middle of the room it takes
                var at = new Pt(middle.X, middle.Y + (points == 3 ? 4 : points == 5 ? 1.5 : 0));
                for (int i = 0; i < all; i++) corners.Add(At(at, i * Turn / all + (points == 4 ? Turn / 8 : 0), star && i % 2 == 1 ? reach * 0.68 : reach));
                return corners;
            };
            canvas.Fill(shape(23), c);
            canvas.Fill(shape(13), new Col(c.R * 0.35f, c.G * 0.35f, c.B * 0.35f));
            return canvas;
        }

        /// Three quarters of a circle that fades out, to be turned while something loads. Pixel by pixel, so the seams don't show.
        public static Canvas Spinner() {
            const int size = 200;
            const double middle = size / 2.0, reach = 82, half = 11, around = Turn * 0.75;
            var pixels = new byte[size * size * 4];
            var head = new Pt(middle + Math.Sin(around) * reach, middle - Math.Cos(around) * reach);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++) {
                    double dx = x + 0.5 - middle, dy = y + 0.5 - middle, angle = Math.Atan2(dx, -dy);
                    if (angle < 0) angle += Turn;
                    double t = angle / around;
                    double cover = angle <= around ? Math.Max(0, Math.Min(1, half + 0.5 - Math.Abs(Math.Sqrt(dx * dx + dy * dy) - reach))) * t : 0;
                    // A round end where it is brightest
                    double end = Math.Max(0, Math.Min(1, half + 0.5 - Math.Sqrt(Math.Pow(x + 0.5 - head.X, 2) + Math.Pow(y + 0.5 - head.Y, 2))));
                    if (end > cover) { cover = end; t = 1; }
                    // The website's violet to its pink
                    int i = (y * size + x) * 4;
                    pixels[i] = (byte)(255 * (0.75 + 0.25 * t));
                    pixels[i + 1] = (byte)(255 * (0.55 - 0.25 * t));
                    pixels[i + 2] = 255;
                    pixels[i + 3] = (byte)(255 * cover);
                }
            return new Canvas(size, size, pixels);
        }

        /// The first picture of a GIF, as a canvas. Null when it is no GIF or a broken one.
        public static Canvas StillOfGif(byte[] gif) {
            if (gif.Length < 13 || !(Starts(gif, "GIF87a") || Starts(gif, "GIF89a"))) return null;
            var input = new GifReader(gif, 6);
            int width = input.Short(), height = input.Short(), flags = input.Byte();
            int clear = -1;
            input.Byte();
            input.Byte();
            if (input.Broken || width < 1 || height < 1 || width > 1024 || height > 1024) return null;
            Col[] colors = null;
            if ((flags & 0x80) != 0) colors = input.Colors(flags);
            while (!input.Broken) {
                int kind = input.Byte();
                if (kind == 0x21) {
                    int about = input.Byte();
                    var data = input.Blocks();
                    if (about == 0xF9 && data.Length >= 4) clear = (data[0] & 1) != 0 ? data[3] : -1;
                    continue;
                }
                if (kind != 0x2C) return null;
                int left = input.Short(), top = input.Short(), w = input.Short(), h = input.Short(), own = input.Byte();
                if ((own & 0x80) != 0) colors = input.Colors(own);
                int smallest = input.Byte();
                if (input.Broken || w < 1 || h < 1 || w > 1024 || h > 1024 || smallest < 1 || smallest > 11) return null;
                var numbers = Unpack(input.Blocks(), smallest, w * h);
                if (numbers.Count == 0 || colors == null) return null;
                var rows = new List<int>();
                if ((own & 0x40) != 0) {
                    foreach (var pass in new[] { (from: 0, step: 8), (from: 4, step: 8), (from: 2, step: 4), (from: 1, step: 2) })
                        for (int y = pass.from; y < h; y += pass.step) rows.Add(y);
                } else for (int y = 0; y < h; y++) rows.Add(y);
                var pixels = new byte[width * height * 4];
                for (int i = 0; i < numbers.Count; i++) {
                    int x = left + i % w, y = top + rows[i / w];
                    int n = numbers[i];
                    if (x >= width || y >= height || n == clear || n >= colors.Length) continue;
                    int at = (y * width + x) * 4;
                    pixels[at] = (byte)(colors[n].R * 255);
                    pixels[at + 1] = (byte)(colors[n].G * 255);
                    pixels[at + 2] = (byte)(colors[n].B * 255);
                    pixels[at + 3] = 255;
                }
                return new Canvas(width, height, pixels);
            }
            return null;
        }

        private static bool Starts(byte[] data, string text) {
            for (int i = 0; i < text.Length; i++) if (data[i] != text[i]) return false;
            return true;
        }

        private sealed class GifReader {
            private readonly byte[] data;
            private int at;
            public bool Broken;

            public GifReader(byte[] data, int at) { this.data = data; this.at = at; }

            public int Byte() {
                if (at >= data.Length) { Broken = true; return 0; }
                return data[at++];
            }

            public int Short() { int low = Byte(); return low | Byte() << 8; }

            public byte[] Blocks() {
                var all = new List<byte>();
                for (int size; (size = Byte()) != 0 && !Broken;) {
                    if (at + size > data.Length) { Broken = true; break; }
                    for (int i = 0; i < size; i++) all.Add(data[at + i]);
                    at += size;
                }
                return all.ToArray();
            }

            public Col[] Colors(int flags) {
                var colors = new Col[2 << (flags & 7)];
                for (int i = 0; i < colors.Length; i++) {
                    float r = Byte() / 255f, g = Byte() / 255f, b = Byte() / 255f;
                    colors[i] = new Col(r, g, b, 1);
                }
                return colors;
            }
        }

        /// The colour numbers a GIF packs with LZW
        private static List<int> Unpack(byte[] packed, int smallest, int count) {
            var output = new List<int>(count);
            int clear = 1 << smallest;
            var before = new int[4096];
            var last = new int[4096];
            var word = new int[4097];
            int size = smallest + 1, next = clear + 2, previous = -1, first = 0;
            uint bits = 0;
            int have = 0, position = 0;
            while (output.Count < count) {
                while (have < size) {
                    if (position >= packed.Length) return output;
                    bits |= (uint)packed[position++] << have;
                    have += 8;
                }
                int code = (int)(bits & ((1u << size) - 1)), letters = 0;
                bits >>= size;
                have -= size;
                if (code == clear) { size = smallest + 1; next = clear + 2; previous = -1; continue; }
                if (code == clear + 1) return output;
                if (code > next || (code == next && previous < 0) || (previous < 0 && code >= clear)) return output;
                int part = code;
                // The one that is only being made now: the last word and its own first letter
                if (code == next) { word[letters++] = first; part = previous; }
                while (part >= clear) { word[letters++] = last[part]; part = before[part]; }
                first = part;
                word[letters++] = first;
                while (letters > 0 && output.Count < count) output.Add(word[--letters]);
                if (previous >= 0 && next < 4096) {
                    before[next] = previous;
                    last[next] = first;
                    if (++next == 1 << size && size < 12) size++;
                }
                previous = code;
            }
            return output;
        }
    }
}
