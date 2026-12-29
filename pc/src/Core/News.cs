// The parts of the news panel that don't need the game: its words, and where it stands. As quest/src/core/news.cpp.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HighSaber.PC.Server {
    public enum NewsState { Soon, On, Over }

    public struct NewsArea { public float Left, Right, Bottom, Top; }

    public static class News {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// Farther right, the panel would be behind the player's back
        public const float Farthest = 170;

        public static NewsState StateOf(NewsItem item, long now) => now < item.Starts ? NewsState.Soon : now < item.Ends ? NewsState.On : NewsState.Over;

        /// "3 days", "1 hour", at least "1 minute"
        public static string Span(long seconds) {
            string Say(long count, string unit) => count + " " + unit + (count == 1 ? "" : "s");
            if (seconds >= 86400) return Say(seconds / 86400, "day");
            if (seconds >= 3600) return Say(seconds / 3600, "hour");
            return Say(Math.Max(1, seconds / 60), "minute");
        }

        /// "Friday 3 June, 5:04 PM": the day and, with `clock`, the time, in the headset's own time
        private static string Moment(long at, bool clock) {
            var local = DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime();
            var text = local.ToString("dddd d MMMM", Inv);
            if (!clock) return text;
            return text + ", " + ((local.Hour + 11) % 12 + 1) + local.ToString(":mm tt", Inv);
        }

        /// What an event says about its times, or the day of a post
        public static string Deadline(NewsItem item, long now) {
            if (!item.IsEvent) return Moment(item.At, false);
            switch (StateOf(item, now)) {
                case NewsState.Soon: return "Starts " + Moment(item.Starts, true) + " (in " + Span(item.Starts - now) + ")\nDeadline " + Moment(item.Ends, true);
                case NewsState.On: return "Deadline " + Moment(item.Ends, true) + " (in " + Span(item.Ends - now) + ")";
                default: return "Ended " + Moment(item.Ends, true);
            }
        }

        /// Safe as a file name whatever the server calls the event: the first 60 characters, letters, digits and '-' kept
        public static string PlaylistFile(string ev) {
            var name = new string((ev ?? "").Take(60).Select(c => c < 128 && (char.IsLetterOrDigit(c) || c == '-') ? c : '_').ToArray());
            return "HighSaber_" + name + ".bplist";
        }

        /// Where a panel of this width, reaching `half` up and down, begins: right of everything in `beside`, and past what it would
        /// touch in `others`. In the middle when nothing is there. When `others` leave no room within reach, they are ignored.
        public static float LeftEdge(IList<NewsArea> beside, IList<NewsArea> others, float width, float half, float gap) {
            float start = -width / 2;
            if (beside.Count > 0) start = beside.Max(a => a.Right) + gap;
            float left = start;
            // Each step passes the right end of one of them, so this ends
            for (bool moved = true; moved;) {
                moved = false;
                foreach (var area in others) {
                    if (area.Top <= -half || area.Bottom >= half || area.Right + gap <= left || area.Left >= left + width) continue;
                    left = area.Right + gap;
                    moved = true;
                }
            }
            return left > Farthest ? start : left;
        }
    }
}
