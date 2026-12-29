// The paths the Quest mod asks, as in quest/src/core/client.cpp. Pure: tested in pc/test/CoreTests.
using System.Collections.Generic;
using System.Linq;

namespace HighSaber.PC.Server {
    public static class Urls {
        private static string E(string part) => Protocol.Escape(part);

        public static string Board(string address, string hash, string mode, string difficulty, int page, int count, BoardFilter view, string modifiers = "") =>
            $"{address}/api/leaderboard/{E(hash)}/{E(mode)}/{E(difficulty)}?page={page}&count={count}&kind={E(view?.Kind)}&scope={E(view?.Scope)}"
            + (string.IsNullOrEmpty(modifiers) ? "" : "&modifiers=" + E(modifiers));

        public static string Attempts(string address, string hash, string mode, string difficulty, int page, int count) =>
            $"{address}/api/attempts/{E(hash)}/{E(mode)}/{E(difficulty)}?page={page}&count={count}";

        public static string PpCurve(string address, string hash, string mode, string difficulty, string modifiers) =>
            $"{address}/api/pp/{E(hash)}/{E(mode)}/{E(difficulty)}?modifiers={E(modifiers)}";

        public static string Worth(string address, string hash, string mode, string difficulty, int score, int pauses, string modifiers) =>
            $"{address}/api/worth/{E(hash)}/{E(mode)}/{E(difficulty)}?score={score}&pauses={pauses}&modifiers={E(modifiers)}";

        public static string Profile(string address, long player) => $"{address}/api/players/{player}";
        public static string Picture(string address, long player, long version) => $"{address}/api/players/{player}/picture?v={version}";
        public static string Friend(string address, long player) => $"{address}/api/players/{player}/friend";
        public static string Run(string address, long score) => $"{address}/api/scores/{score}";
        public static string Replay(string address, long score) => $"{address}/api/scores/{score}/replay.bsor";
        public static string Coach(string address, long score) => $"{address}/api/scores/{score}/coach";
        public static string Requests(string address) => $"{address}/api/requests";
        public static string Scores(string address) => $"{address}/api/scores";
        public static string Attempt(string address, string ending) => $"{address}/api/attempts?ending={E(ending)}";
        public static string News(string address) => $"{address}/api/news";
        public static string EventPicture(string address, string ev) => $"{address}/api/events/{E(ev)}/picture";
        public static string EventFile(string address, string ev) => $"{address}/api/events/{E(ev)}/file";
        public static string Mod(string address, string game) => $"{address}/api/mod?game={E(game)}";
        public static string Download(string address, string file) => $"{address}/api/downloads/{E(file)}";
        public static string Me(string address) => $"{address}/api/me";
        public static string Ping(string address) => $"{address}/api/ping";
        public static string LinkStart(string address) => $"{address}/api/link/start";
        public static string LinkPoll(string address, string poll) => $"{address}/api/link/{E(poll)}";
        public static string LinkSecret(string address) => $"{address}/api/link/secret";

        /// The picture of a post is only taken when it is on the same server
        public static string PostPicture(string address, string picture) => picture.StartsWith("/api/") ? address + picture : null;

        /// Letters and digits only: the hash of a map, or a secret, goes into a JSON string unescaped in the Quest mod
        public static string Plain(string text) => new string((text ?? "").Where(c => c < 128 && char.IsLetterOrDigit(c)).ToArray());
    }

    public static class Address {
        /// "192.168.1.5" → "http://192.168.1.5:7490", "me.example.net" → "https://me.example.net". Empty when it is no address.
        public static string Normalize(string typed) {
            typed = new string((typed ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
            string scheme = "";
            int at = typed.IndexOf("://", System.StringComparison.Ordinal);
            if (at >= 0) {
                scheme = typed.Substring(0, at);
                typed = typed.Substring(at + 3);
                if (scheme != "http" && scheme != "https") return "";
            }
            int cut = typed.IndexOfAny(new[] { '/', '?', '#' });
            if (cut >= 0) typed = typed.Substring(0, cut);
            if (typed.Length == 0 || typed.Length > 253 || !typed.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == ':'))) return "";
            int colon = typed.IndexOf(':');
            string host = colon < 0 ? typed : typed.Substring(0, colon), port = colon < 0 ? "" : typed.Substring(colon + 1);
            if (host.Length == 0) return "";
            if (colon >= 0 && (port.Length == 0 || port.Length > 5 || !port.All(c => c >= '0' && c <= '9') || int.Parse(port) == 0 || int.Parse(port) > 65535)) return "";
            // A numeric address or a bare name is a PC at home, anything else is on the internet
            bool home = host.Trim('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.').Length == 0 || !host.Contains('.') || host.EndsWith(".local") || host.EndsWith(".lan");
            if (scheme.Length == 0) scheme = home || port.Length > 0 ? "http" : "https";
            if (port.Length == 0 && scheme == "http" && home) port = "7490";
            return scheme + "://" + host + (port.Length == 0 ? "" : ":" + port);
        }

        /// Where a typed address may mean: a name on Tailscale is served over https, or is the PC itself on port 7490
        public static List<string> Candidates(string typed) {
            var address = Normalize(typed);
            var all = new List<string>();
            if (address.Length == 0) return all;
            all.Add(address);
            if (address.StartsWith("https://") && address.EndsWith(".ts.net") && (typed ?? "").IndexOf("://", System.StringComparison.Ordinal) < 0)
                all.Add("http" + address.Substring(5) + ":7490");
            return all;
        }
    }
}
