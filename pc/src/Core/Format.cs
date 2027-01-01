// Text the mod shows, as quest/src/ui/format.cpp. Rich text tags are TextMeshPro's; names of others go through Plain.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace HighSaber.PC.Server {
    public static class Format {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// Text of others, without the tags TextMeshPro would follow. Longer than `longest` letters: cut and "…".
        public static string Plain(string text, int longest = 60) {
            var output = new StringBuilder();
            int letters = 0;
            foreach (char c in text ?? "") {
                // A letter is counted once, when it starts (a surrogate's second half doesn't count)
                if (!char.IsLowSurrogate(c) && ++letters > longest) return output + "…";
                if (c == '<') output.Append('‹');
                else if (c == '>') output.Append('›');
                else output.Append(c);
            }
            return output.ToString();
        }

        /// From BeatLeader's colours: pale at low accuracy, red near 100%
        public static string Accuracy(double accuracy) {
            double t = Math.Pow(Math.Max(0, Math.Min(1, accuracy)), 14.0);
            int Mix(double a, double b) => (int)((a + (b - a) * t) * 255);
            return $"<color=#{Mix(0.93, 1):X2}{Mix(1, 0.39):X2}{Mix(0.62, 0.28):X2}>{(accuracy * 100).ToString("0.00", Inv)}<size=70%>%</size></color>";
        }

        public static string Pp(double pp) => $"<color=#C08BFF>{pp.ToString("0.00", Inv)}<size=70%>pp</size></color>";

        /// PP, global rank and country rank after a play, the last only for players with a country
        public static List<Gain> Gains(Change c) {
            Gain Place(string of, int before, int now) {
                // A smaller number is a better rank. Without one from before there is nothing to compare
                int up = before > 0 ? before - now : 0;
                return new Gain { Now = of + " #" + now.ToString(Inv), By = up == 0 ? "" : Math.Abs(up).ToString(Inv), Way = Math.Sign(up) };
            }
            double more = c.Pp - c.PpBefore;
            int way = more >= 0.005 ? 1 : more <= -0.005 ? -1 : 0;
            var gains = new List<Gain> { new Gain { Now = c.Pp.ToString("0.00", Inv) + "pp", By = way == 0 ? "" : Math.Abs(more).ToString("0.00", Inv), Way = way } };
            if (c.Rank > 0) gains.Add(Place("Global", c.RankBefore, c.Rank));
            bool plain = c.Country.Length == 2 && c.Country.All(l => l < 128 && char.IsLetter(l));
            if (c.CountryRank > 0) gains.Add(Place(plain ? c.Country : "Country", c.CountryRankBefore, c.CountryRank));
            return gains;
        }

        /// What to say about a score that is on an event's leaderboard
        public static string EventNews(EventResult e) => e.Rank <= 0 ? "Your best in the event stays"
            : $"#{e.Rank} in the event. " + (e.Beats ? "It replaces your best when the event ends" : "Your best outside of it stays");

        /// With the modifiers it is for, such as 9.81★ SF DA
        public static string StarRating(Stars stars) {
            var text = stars.Value.ToString("0.00", Inv) + "★";
            if (string.IsNullOrEmpty(stars.Modifiers)) return text;
            return text + " <size=80%><color=#8CFFFF>" + stars.Modifiers.Replace(',', ' ') + "</color></size>";
        }

        /// Their tags in their colours, with a space after each. At most `most` of them.
        public static string Clans(IList<ClanTag> clans, int most = 2) {
            var output = new StringBuilder();
            for (int i = 0; i < Math.Min(most, clans.Count); i++) output.Append($"<color={clans[i].Color}>{Plain(clans[i].Tag, 4)}</color> ");
            return output.ToString();
        }

        /// "GN +35%   PM +32%"
        public static string Modifiers(IEnumerable<KeyValuePair<string, double>> modifiers) {
            var output = new StringBuilder();
            foreach (var m in modifiers) {
                if (output.Length > 0) output.Append("   ");
                output.Append("<color=#B0A8D6>").Append(Plain(m.Key, 4)).Append("</color> +").Append((m.Value * 100).ToString("0", Inv)).Append('%');
            }
            return output.ToString();
        }

        /// 1234567 → "1 234 567"
        public static string Number(int value) {
            var text = value.ToString(Inv);
            for (int at = text.Length - 3; at > (value < 0 ? 1 : 0); at -= 3) text = text.Insert(at, " ");
            return text;
        }

        /// "just now", "3 minutes ago", "1 year ago"
        public static string Ago(long then, long now) {
            long past = Math.Max(0, now - then);
            string Say(long count, string unit) => $"{count} {unit}{(count == 1 ? "" : "s")} ago";
            if (past < 60) return "just now";
            if (past < 3600) return Say(past / 60, "minute");
            if (past < 86400) return Say(past / 3600, "hour");
            if (past < 86400 * 30) return Say(past / 86400, "day");
            if (past < 86400 * 365) return Say(past / (86400 * 30), "month");
            return Say(past / (86400 * 365), "year");
        }

        /// As in "June 23, 2027", in the headset's own time
        public static string Date(long unixSeconds) {
            var at = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
            return at.ToString("MMMM d, yyyy", Inv);
        }

        /// "2:05"
        public static string Clock(double seconds) {
            int whole = Math.Max(0, (int)seconds);
            return $"{whole / 60}:{whole % 60:00}";
        }

        /// What the accuracy chart shows where it is pointed at. The mistakes are in the colours of their marks
        public static string Moment(ChartMoment m) {
            const string dim = "<color=#B0A8D6>";
            var text = $"<b>{Clock(m.Time)}</b>   " + (m.Accuracy > 0 ? Accuracy(m.Accuracy) : dim + "Before the first note</color>");
            if (m.Mistakes > 0) text += $"   {dim}{(m.Mistakes == 1 ? "1 mistake" : m.Mistakes + " mistakes")} so far</color>";
            string Here(int count, string color, string name) => count == 0 ? "" : $"   <color={color}>{name}{(count > 1 ? " ×" + count : "")}</color>";
            return text + Here(m.Misses, "#FF8B7A", "Missed") + Here(m.BadCuts, "#FFD76A", "Bad cut") + Here(m.Bombs, "#8FC7FF", "Bomb");
        }

        /// "FC" and the modifiers, after the accuracy in a row
        public static string Marks(Score score) {
            var marks = score.FullCombo ? "FC" : "";
            if (!string.IsNullOrEmpty(score.Modifiers)) marks += (marks.Length == 0 ? "" : ",") + Plain(score.Modifiers);
            return marks;
        }

        /// "Failed at 42%", or empty for a clear
        public static string Ending(Score score) {
            if (!score.Failed) return "";
            var how = score.Ending == "quit" ? "Quit" : score.Ending == "restart" ? "Restarted" : score.Ending == "lower" ? "Cleared" : "Failed";
            return score.Reached > 0 && score.Reached < 1 ? $"{how} at {(score.Reached * 100).ToString("0", Inv)}%" : how;
        }
    }
}
