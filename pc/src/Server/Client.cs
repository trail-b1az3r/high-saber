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
        public static ServerLink Current => new ServerLink(HighSaber.PC.Server.Address.Normalize(Plugin.Config.ServerAddress), Plugin.Config.Token);

        /// Kept for the link view; the rules are in Address.Normalize
        public static string NormalizeAddress(string typed) => HighSaber.PC.Server.Address.Normalize(typed);
    }

    public class Answer<T> {
        public T Value;
        public bool HasValue;
        /// Why there is no value, for the player to read
        public string Error = "";
        public int Status;
    }

    /// What the mod asks the server. The same calls as quest/src/core/client.cpp; the paths are in Urls. Every call is async and must not run on the main thread.
    internal static class Client {
        private static Answer<T> Read<T>(Response response, Func<JToken, T> read) {
            var answer = new Answer<T> { Status = response.Status };
            if (response.Status == 0) {
                answer.Error = "Your HighSaber server didn't answer.";
                return answer;
            }
            try {
                if (JToken.Parse(response.Text) is JObject document) {
                    if (response.Ok) { answer.Value = read(document); answer.HasValue = true; }
                    else answer.Error = Protocol.Text(document, "error");
                }
            } catch (Exception) { }
            if (!answer.HasValue && answer.Error.Length == 0) answer.Error = "The server gave an answer HighSaber can't read.";
            return answer;
        }

        /// For answers that are files: a PNG, a replay, a playlist
        private static Answer<byte[]> Bytes(Response response, Func<byte[], bool> valid, string wrong) {
            if (response.Status == 0) return new Answer<byte[]> { Error = "Your HighSaber server didn't answer." };
            if (response.Ok && response.Body.Length > 0 && valid(response.Body)) return new Answer<byte[]> { Value = response.Body, HasValue = true, Status = response.Status };
            var error = wrong;
            if (!response.Ok) {
                try { if (JToken.Parse(response.Text) is JObject d && Protocol.Text(d, "error").Length > 0) error = Protocol.Text(d, "error"); } catch (Exception) { }
            }
            return new Answer<byte[]> { Error = error, Status = response.Status };
        }

        private static bool Png(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G';

        public static async Task<bool> IsHighSaber(string address) {
            var name = Read(await Http.Get(Urls.Ping(address), "", 6), v => Protocol.Text(v, "name"));
            return name.Value == "HighSaber";
        }

        public static async Task<Answer<LinkCode>> StartLink(string address) =>
            Read(await Http.Post(Urls.LinkStart(address), "", null, 15), v => new LinkCode { Code = Protocol.Text(v, "code"), Poll = Protocol.Text(v, "poll") });

        public static async Task<Answer<LinkState>> PollLink(string address, string poll) =>
            Read(await Http.Get(Urls.LinkPoll(address, poll), ""), Protocol.ReadLink);

        /// With the secret from the player's page on the website, however it was typed
        public static async Task<Answer<LinkState>> LinkWithSecret(string address, string secret) =>
            Read(await Http.Post(Urls.LinkSecret(address), "", Encoding.UTF8.GetBytes("{\"secret\":\"" + Urls.Plain(secret) + "\"}"), 15, "application/json"), Protocol.ReadLink);

        public static async Task<Answer<Player>> GetMe(ServerLink server) =>
            Read(await Http.Get(Urls.Me(server.Address), server.Token), Protocol.ReadPlayer);

        public static async Task<Answer<Profile>> GetProfile(ServerLink server, long player) =>
            Read(await Http.Get(Urls.Profile(server.Address, player), server.Token), Protocol.ReadProfile);

        /// The picture as the server sends it: PNG, JPEG or GIF. The caller shows it.
        public static async Task<Answer<byte[]>> GetPicture(ServerLink server, long player, long version) {
            var response = await Http.Get(Urls.Picture(server.Address, player, version), server.Token, 30);
            return Bytes(response, b => (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) || Png(b) || (b.Length > 4 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8'), "There is no picture.");
        }

        /// scope: empty for everyone, friends or clan. Played is the map's stars with the modifiers asked for.
        public static async Task<Answer<Board>> GetBoard(ServerLink server, string hash, string mode, string difficulty, int page, int count, BoardFilter view, string modifiers = "") {
            var answer = Read(await Http.Get(Urls.Board(server.Address, hash, mode, difficulty, page, count, view, modifiers), server.Token), Protocol.ReadBoard);
            if (answer.HasValue) {
                var b = answer.Value;
                b.Played = b.State == "ranked" || b.State == "rated"
                    ? await StarsWith(server, hash, mode, difficulty, modifiers, b.Stars)
                    : b.Stars;
            }
            return answer;
        }

        /// Every run of the player on this map, the latest first. Nobody else gets to see the failed ones.
        public static async Task<Answer<Board>> GetAttempts(ServerLink server, string hash, string mode, string difficulty, int page, int count) =>
            Read(await Http.Get(Urls.Attempts(server.Address, hash, mode, difficulty, page, count), server.Token), v => Protocol.ReadAttempts(v, page, count));

        public static async Task<Answer<PpCurve>> GetPpCurve(ServerLink server, string hash, string mode, string difficulty, string modifiers) =>
            Read(await Http.Get(Urls.PpCurve(server.Address, hash, mode, difficulty, modifiers), server.Token), Protocol.ReadPpCurve);

        /// The map's stars as they are with these modifiers. The same ones when the server doesn't say.
        public static async Task<Stars> StarsWith(ServerLink server, string hash, string mode, string difficulty, string modifiers, Stars plain) {
            if (string.IsNullOrEmpty(modifiers)) return plain;
            var answer = await GetPpCurve(server, hash, mode, difficulty, modifiers);
            if (!answer.HasValue || answer.Value.Rating == null) return plain;
            var stars = answer.Value.Rating;
            stars.Type = plain.Type;
            stars.Signs = plain.Signs;
            stars.Modifiers = modifiers;
            return stars;
        }

        /// Asks for the map to be ranked. Gives how many players want that.
        public static async Task<Answer<int>> RequestRanking(ServerLink server, string hash) =>
            Read(await Http.Post(Urls.Requests(server.Address), server.Token, Encoding.UTF8.GetBytes("{\"hash\":\"" + Urls.Plain(hash) + "\"}"), 20, "application/json"), v => Protocol.Int(v, "count"));

        /// No value when the INFO section doesn't say what was played, or the server can't tell
        public static async Task<Answer<Worth>> GetWorth(ServerLink server, byte[] bsrp) {
            JObject info;
            try { info = JObject.Parse(Encoding.UTF8.GetString(Bsrp.ReadSection(bsrp, "INFO") ?? Array.Empty<byte>())); } catch { return new Answer<Worth>(); }
            if (info["score"] == null || Protocol.Text(info, "hash").Length == 0) return new Answer<Worth>();
            var url = Urls.Worth(server.Address, Protocol.Text(info, "hash"), Protocol.Text(info, "mode"), Protocol.Text(info, "difficulty"),
                Protocol.Int(info, "score"), Protocol.Int(info, "pauses"), Protocol.Text(info, "modifiers"));
            return Read(await Http.Get(url, server.Token), v => new Worth {
                Send = v["send"] == null || Protocol.Flag(v, "send"), Pp = Protocol.Number(v["best"], "pp"), Accuracy = Protocol.Number(v["best"], "accuracy"), All = Protocol.Flag(v, "all"),
            });
        }

        public static async Task<Answer<Score>> SendScore(ServerLink server, byte[] bsrp) =>
            Read(await Http.Post(Urls.Scores(server.Address), server.Token, bsrp, 180), Protocol.ReadScore);

        /// A run that was failed, quit or restarted, as a BSOR or BSRP
        public static async Task<Answer<Score>> SendAttempt(ServerLink server, byte[] file, string ending) =>
            Read(await Http.Post(Urls.Attempt(server.Address, ending), server.Token, file, 180), Protocol.ReadScore);

        /// Adds or removes a friend. Gives whether they are one now
        public static async Task<Answer<bool>> SetFriend(ServerLink server, long player, bool on) =>
            Read(await Http.Do(on ? "PUT" : "DELETE", Urls.Friend(server.Address, player), server.Token), v => Protocol.Flag(v, "friend"));

        public static async Task<Answer<PlayedRun>> GetRun(ServerLink server, long score) =>
            Read(await Http.Get(Urls.Run(server.Address, score), server.Token, 60), Protocol.ReadRun);

        /// The replay as a BSOR file
        public static async Task<Answer<byte[]>> GetReplay(ServerLink server, long score) {
            var response = await Http.Get(Urls.Replay(server.Address, score), server.Token, 120);
            return Bytes(response, b => b.Length > 0, "The replay could not be fetched.");
        }

        public static async Task<Answer<Coaching>> GetCoaching(ServerLink server, long score) =>
            Read(await Http.Post(Urls.Coach(server.Address, score), server.Token, Array.Empty<byte>(), 600), Protocol.ReadCoaching);

        /// The headset doesn't have to be linked for this one
        public static async Task<Answer<List<NewsItem>>> GetNews(ServerLink server) =>
            Read(await Http.Get(Urls.News(server.Address), server.Token), Protocol.ReadNews);

        /// The PNG at the address in a post
        public static async Task<Answer<byte[]>> GetPostPicture(ServerLink server, string picture) {
            var address = Urls.PostPicture(server.Address, picture ?? "");
            if (address == null) return new Answer<byte[]> { Error = "There is no picture." };
            return Bytes(await Http.Get(address, server.Token, 30), Png, "There is no picture.");
        }

        /// The covers of the event's hardest maps in one PNG
        public static async Task<Answer<byte[]>> GetEventPicture(ServerLink server, string ev) =>
            Bytes(await Http.Get(Urls.EventPicture(server.Address, ev), server.Token, 60), Png, "There is no picture.");

        /// The event's maps as a .bplist, checked to have songs in it
        public static async Task<Answer<byte[]>> GetEventPlaylist(ServerLink server, string ev) {
            var response = await Http.Get(Urls.EventFile(server.Address, ev), server.Token, 30);
            var songs = Read(response, v => Protocol.Child(v, "songs") is JArray list && list.Count > 0);
            if (!songs.HasValue) return new Answer<byte[]> { Error = songs.Error, Status = songs.Status };
            if (!songs.Value) return new Answer<byte[]> { Error = "This event has no maps yet.", Status = songs.Status };
            return Bytes(response, b => b.Length > 0, "This event has no maps yet.");
        }

        public static async Task<Answer<ModUpdate>> GetModUpdate(ServerLink server, string game) =>
            Read(await Http.Get(Urls.Mod(server.Address, game), server.Token), Protocol.ReadModUpdate);

        /// The mod's file. Cut off on the way (a size that isn't the one the server gave): no value.
        public static async Task<Answer<byte[]>> GetModFile(ServerLink server, ModUpdate update) {
            var response = await Http.Get(Urls.Download(server.Address, update.File), server.Token, 600);
            if (response.Ok && update.Size > 0 && response.Body.Length != update.Size) response = new Response(0, null);
            return Bytes(response, b => b.Length > 0, "The new version could not be fetched.");
        }
    }
}
