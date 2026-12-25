using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace HighSaber.PC.Server {
    /// A server and the game's key for it
    public readonly struct ServerLink {
        public readonly string Address, Token;
        public ServerLink(string address, string token) { Address = address; Token = token; }
        public bool Linked => !string.IsNullOrEmpty(Address) && !string.IsNullOrEmpty(Token);
        public static ServerLink Current => new ServerLink(NormalizeAddress(Plugin.Config.ServerAddress), Plugin.Config.Token);

        /// "192.168.1.5" → "http://192.168.1.5:7490", "me.example.net" → "https://me.example.net". Empty when it is no address. As in the Quest mod.
        public static string NormalizeAddress(string typed) {
            typed = new string((typed ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();
            string scheme = "";
            int at = typed.IndexOf("://", StringComparison.Ordinal);
            if (at >= 0) {
                scheme = typed.Substring(0, at);
                typed = typed.Substring(at + 3);
                if (scheme != "http" && scheme != "https") return "";
            }
            int cut = typed.IndexOfAny(new[] { '/', '?', '#' });
            if (cut >= 0) typed = typed.Substring(0, cut);
            if (typed.Length == 0 || typed.Length > 253 || !typed.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == ':')) return "";
            int colon = typed.IndexOf(':');
            string host = colon < 0 ? typed : typed.Substring(0, colon), port = colon < 0 ? "" : typed.Substring(colon + 1);
            if (host.Length == 0) return "";
            if (colon >= 0 && (port.Length == 0 || port.Length > 5 || !port.All(char.IsDigit) || int.Parse(port) == 0 || int.Parse(port) > 65535)) return "";
            bool home = host.Trim('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.').Length == 0 || !host.Contains('.') || host.EndsWith(".local") || host.EndsWith(".lan");
            if (scheme.Length == 0) scheme = home || port.Length > 0 ? "http" : "https";
            if (port.Length == 0 && scheme == "http" && home) port = "7490";
            return scheme + "://" + host + (port.Length == 0 ? "" : ":" + port);
        }
    }

    public class Answer<T> {
        public T Value;
        public bool HasValue;
        /// Why there is no value, for the player to read
        public string Error = "";
        public int Status;
    }

    public class ClanTag { public string Tag = "", Color = "#B0A8D6"; }

    public class Score {
        public long Id, PlayerId, SetAt;
        public string Player = "", Modifiers = "", Headset = "", State = "", Ending = "";
        public int Rank, BaseScore, Misses, BadCuts, Bombs, Walls, Pauses, MaxCombo, PausePenalty;
        public double Accuracy, Pp;
        public bool Failed, FullCombo;
        public List<ClanTag> Clans = new List<ClanTag>();
    }

    public class Stars { public double Value, Pass, Acc, Tech; public string Type = ""; }

    public class Board {
        /// ranked, rated, unranked, unrated, pending or unrequested
        public string State = "";
        public Stars Stars = new Stars();
        public string Request = "";
        public bool Requested;
        public int Total, Page = 1, PageSize = 10;
        public List<Score> Scores = new List<Score>();
        public Score Mine;
        public string Event = "";
    }

    public class LinkCode { public string Code = "", Poll = ""; }
    public class LinkState { public bool Linked; public string Token = "", Name = ""; }
    public class Player { public long Id; public string Name = ""; public double Pp; public int Rank; }
    /// Whether a finished run beats the player's best on its map. All: the server keeps every run of this player whole
    public class Worth { public bool Send = true, All; public double Pp, Accuracy; }

    /// What the mod asks the server. The same calls as quest/src/core/client.cpp.
    internal static class Client {
        private static string Text(JToken o, string name) => o?[name]?.Type == JTokenType.String ? (string)o[name] : "";
        private static double Number(JToken o, string name) => o?[name] is JValue v && (v.Type == JTokenType.Float || v.Type == JTokenType.Integer) ? (double)v : 0;
        private static int Int(JToken o, string name) => (int)Math.Max(-2e9, Math.Min(2e9, Number(o, name)));
        private static long Long(JToken o, string name) => o?[name] is JValue v && v.Type == JTokenType.Integer ? (long)v : 0;
        private static bool Flag(JToken o, string name) => o?[name] is JValue v && v.Type == JTokenType.Boolean && (bool)v;

        private static string Escape(string part) => Uri.EscapeDataString(part ?? "");

        private static Answer<T> Read<T>(Response response, Func<JObject, T> read) {
            var answer = new Answer<T> { Status = response.Status };
            if (response.Status == 0) {
                answer.Error = "Your HighSaber server didn't answer.";
                return answer;
            }
            try {
                if (JToken.Parse(response.Text) is JObject document) {
                    if (response.Ok) { answer.Value = read(document); answer.HasValue = true; }
                    else answer.Error = Text(document, "error");
                }
            } catch (Exception) { }
            if (!answer.HasValue && answer.Error.Length == 0) answer.Error = "The server gave an answer HighSaber can't read.";
            return answer;
        }

        private static Score ReadScore(JToken v) => new Score {
            Id = Long(v, "id"), PlayerId = Long(v, "playerId"), SetAt = Long(v, "setAt"),
            Player = Text(v, "playerName"), Modifiers = Text(v, "modifiers"), Headset = Text(v, "hmd"), State = Text(v, "state"), Ending = Text(v, "ending"),
            Rank = Int(v, "rank"), BaseScore = Int(v, "baseScore"), Misses = Int(v, "misses"), BadCuts = Int(v, "badCuts"), Bombs = Int(v, "bombs"), Walls = Int(v, "walls"),
            Pauses = Int(v, "pauses"), PausePenalty = Int(v, "pausePenalty"), MaxCombo = Int(v, "maxCombo"),
            Accuracy = Number(v, "accuracy"), Pp = Number(v, "pp"), Failed = Flag(v, "failed"), FullCombo = Flag(v, "fullCombo"),
        };

        private static List<ClanTag> ReadClans(JToken list) {
            var clans = new List<ClanTag>();
            if (list is JArray all) foreach (var c in all) {
                var clan = new ClanTag { Tag = Text(c, "tag"), Color = Text(c, "color") };
                // It ends up inside of a tag TextMeshPro follows
                bool plain = clan.Color.Length == 7 && clan.Color[0] == '#' && clan.Color.Skip(1).All(Uri.IsHexDigit);
                if (!plain) clan.Color = "#B0A8D6";
                if (clan.Tag.Length > 0) clans.Add(clan);
            }
            return clans;
        }

        private static LinkState ReadLink(JToken v) => new LinkState { Linked = Flag(v, "linked"), Token = Text(v, "token"), Name = Text(v, "name") };

        public static async Task<bool> IsHighSaber(string address) {
            var name = Read(await Http.Get(address + "/api/ping", "", 6), v => Text(v, "name"));
            return name.Value == "HighSaber";
        }

        public static async Task<Answer<LinkCode>> StartLink(string address) =>
            Read(await Http.Post(address + "/api/link/start", "", null, 15), v => new LinkCode { Code = Text(v, "code"), Poll = Text(v, "poll") });

        public static async Task<Answer<LinkState>> PollLink(string address, string poll) =>
            Read(await Http.Get(address + "/api/link/" + Escape(poll), ""), ReadLink);

        /// With the secret from the player's page on the website, however it was typed
        public static async Task<Answer<LinkState>> LinkWithSecret(string address, string secret) {
            // Letters and digits only, so nothing in it has to be escaped
            var plain = new string((secret ?? "").Where(char.IsLetterOrDigit).ToArray());
            return Read(await Http.Post(address + "/api/link/secret", "", Encoding.UTF8.GetBytes("{\"secret\":\"" + plain + "\"}"), 15, "application/json"), ReadLink);
        }

        public static async Task<Answer<Player>> GetMe(ServerLink server) =>
            Read(await Http.Get(server.Address + "/api/me", server.Token), v => new Player { Id = Long(v, "id"), Name = Text(v, "name"), Pp = Number(v, "pp"), Rank = Int(v, "rank") });

        /// scope: empty for everyone, friends or clan
        public static async Task<Answer<Board>> GetBoard(ServerLink server, string hash, string mode, string difficulty, int page, int count, string scope = "") {
            var url = $"{server.Address}/api/leaderboard/{Escape(hash)}/{Escape(mode)}/{Escape(difficulty)}?page={page}&count={count}&kind=&scope={Escape(scope)}";
            return Read(await Http.Get(url, server.Token), v => {
                var b = new Board();
                var map = v["map"];
                var rating = map?["ratings"]?["none"];
                b.State = Text(map, "state");
                b.Stars = new Stars { Value = Number(rating, "stars"), Pass = Number(rating, "pass"), Acc = Number(rating, "acc"), Tech = Number(rating, "tech"), Type = Text(map, "type") };
                b.Event = Text(v["event"], "name");
                b.Request = Text(v["request"], "state");
                b.Requested = Flag(v["request"], "mine");
                b.Total = Int(v, "total"); b.Page = Int(v, "page"); b.PageSize = Math.Max(1, Int(v, "pageSize"));
                if (v["scores"] is JArray scores) foreach (var s in scores) b.Scores.Add(ReadScore(s));
                if (v["mine"] is JObject mine) b.Mine = ReadScore(mine);
                var clans = v["clans"];
                foreach (var s in b.Scores.Concat(b.Mine == null ? Enumerable.Empty<Score>() : new[] { b.Mine })) s.Clans = ReadClans(clans?[s.PlayerId.ToString()]);
                return b;
            });
        }

        /// Asks for the map to be ranked. Gives how many players want that.
        public static async Task<Answer<int>> RequestRanking(ServerLink server, string hash) {
            var plain = new string((hash ?? "").Where(char.IsLetterOrDigit).ToArray());
            return Read(await Http.Post(server.Address + "/api/requests", server.Token, Encoding.UTF8.GetBytes("{\"hash\":\"" + plain + "\"}"), 20, "application/json"), v => Int(v, "count"));
        }

        /// No value when the INFO section doesn't say what was played, or the server can't tell
        public static async Task<Answer<Worth>> GetWorth(ServerLink server, byte[] bsrp) {
            JObject info;
            try { info = JObject.Parse(Encoding.UTF8.GetString(Bsrp.ReadSection(bsrp, "INFO") ?? Array.Empty<byte>())); } catch { return new Answer<Worth>(); }
            if (info["score"] == null || Text(info, "hash").Length == 0) return new Answer<Worth>();
            var url = $"{server.Address}/api/worth/{Escape(Text(info, "hash"))}/{Escape(Text(info, "mode"))}/{Escape(Text(info, "difficulty"))}" +
                      $"?score={Int(info, "score")}&pauses={Int(info, "pauses")}&modifiers={Escape(Text(info, "modifiers"))}";
            return Read(await Http.Get(url, server.Token), v => new Worth {
                Send = v["send"] == null || Flag(v, "send"), Pp = Number(v["best"], "pp"), Accuracy = Number(v["best"], "accuracy"), All = Flag(v, "all")
            });
        }

        public static async Task<Answer<Score>> SendScore(ServerLink server, byte[] bsrp) =>
            Read(await Http.Post(server.Address + "/api/scores", server.Token, bsrp, 180), v => ReadScore(v));

        /// A run that was failed, quit or restarted, as a BSOR or BSRP
        public static async Task<Answer<Score>> SendAttempt(ServerLink server, byte[] file, string ending) =>
            Read(await Http.Post(server.Address + "/api/attempts?ending=" + Escape(ending), server.Token, file, 180), v => ReadScore(v));
    }
}
