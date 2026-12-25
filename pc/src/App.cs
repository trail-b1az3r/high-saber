using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HighSaber.PC.Server;
using IPA.Utilities;
using IPA.Utilities.Async;

namespace HighSaber.PC {
    /// What the parts of the mod share: the upload queue, and what it last did. As quest/src/app.cpp and core/uploads.cpp.
    internal static class App {
        public enum Step { Idle, Sending, Sent, Lower, Refused, Waiting }

        public class PostState {
            public Step Step = Step.Idle;
            public int Left;
            public string Message = "";
            public Score Score;
            public bool Attempt;
            public Worth Best;
        }

        // Refused recordings are kept for a while, in case the server was wrong
        private const int KeptRefused = 20;
        /// Without a server, attempts would fill the PC
        private const int KeptAttempts = 50;

        public static string Folder => Path.Combine(UnityGame.UserDataPath, "HighSaber");
        private static string Pending => Path.Combine(Folder, "pending");
        private static string Refused => Path.Combine(Folder, "refused");

        public static PostState State { get; private set; } = new PostState();
        /// On the main thread when a post moves on or the link changes
        public static event Action Changed;

        private static readonly SemaphoreSlim wake = new SemaphoreSlim(0);
        private static readonly object counterLock = new object();
        private static int counter;

        public static void Start() {
            Directory.CreateDirectory(Pending);
            Directory.CreateDirectory(Refused);
            Task.Run(Loop);
        }

        public static void NotifyChanged() => UnityMainThreadTaskScheduler.Factory.StartNew(() => {
            try { Changed?.Invoke(); } catch (Exception e) { Plugin.Log.Error(e); }
        });

        private static void Report(PostState state) {
            State = state;
            NotifyChanged();
        }

        public static void SetLink(string address, string token, string name) {
            Plugin.Config.Address = address == PluginConfig.DefaultAddress ? "" : address;
            Plugin.Config.Token = token;
            Plugin.Config.Name = name;
            Plugin.Config.Changed();
            RetryPosts();
            NotifyChanged();
        }

        public static void RetryPosts() => wake.Release();

        /// Queues a recording. Any thread. ending: empty for a clear, otherwise failed, quit or restart
        public static void Post(byte[] bsrp, string ending) {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string name;
            lock (counterLock) name = $"{now}-{counter++}{(ending.Length > 0 ? "-" + ending : "")}";
            var half = Path.Combine(Pending, name + ".part");
            try {
                File.WriteAllBytes(half, bsrp);
                File.Move(half, Path.Combine(Pending, name + ".bsrp"));
            } catch (Exception e) {
                Plugin.Log.Error("The run couldn't be kept: " + e.Message);
                try { File.Delete(half); } catch { }
                return;
            }
            var attempts = Files(Pending).Where(f => EndingOf(f).Length > 0).ToList();
            for (int old = 0; old + KeptAttempts < attempts.Count; old++) TryDelete(attempts[old]);
            wake.Release();
        }

        private static string[] Files(string folder) {
            try { return Directory.GetFiles(folder).Where(f => f.EndsWith(".bsrp") || f.EndsWith(".bsor")).OrderBy(f => f, StringComparer.Ordinal).ToArray(); } catch { return Array.Empty<string>(); }
        }

        /// How an attempt ended, or nothing for a clear: 1700000000000-3-quit.bsrp
        private static string EndingOf(string file) {
            var stem = Path.GetFileNameWithoutExtension(file);
            var last = stem.Substring(stem.LastIndexOf('-') + 1);
            return last.Length == 0 || char.IsDigit(last[0]) ? "" : last;
        }

        private static void TryDelete(string file) { try { File.Delete(file); } catch { } }

        private static async Task Loop() {
            int pause = 0;
            while (true) {
                int left;
                try { left = await SendAll(); } catch (Exception e) { Plugin.Log.Error(e); left = 1; }
                pause = left == 0 ? 0 : Math.Min(300, Math.Max(15, pause * 2));
                bool woken = left == 0 ? await wake.WaitAsync(Timeout.Infinite) : await wake.WaitAsync(TimeSpan.FromSeconds(pause));
                if (woken) pause = 0;
            }
        }

        private static async Task<int> SendAll() {
            var files = Files(Pending);
            for (int i = 0; i < files.Length; i++) {
                int left = files.Length - i;
                var to = ServerLink.Current;
                if (!to.Linked) {
                    Report(new PostState { Step = Step.Waiting, Left = left, Message = "Link this game to post your scores." });
                    return left;
                }
                var ending = EndingOf(files[i]);
                bool attempt = ending.Length > 0;
                byte[] bytes;
                try { bytes = File.ReadAllBytes(files[i]); } catch { bytes = Array.Empty<byte>(); }
                Report(new PostState { Step = Step.Sending, Left = left, Message = attempt ? "Saving your attempt" : "Posting your score", Attempt = attempt });
                if (!attempt) {
                    var worth = await Client.GetWorth(to, bytes);
                    if (worth.HasValue && !worth.Value.Send) {
                        TryDelete(files[i]);
                        Report(new PostState { Step = Step.Lower, Left = left - 1, Best = worth.Value });
                        continue;
                    }
                }
                // Only of some players the server keeps more of an attempt than the recording
                if (attempt && files[i].EndsWith(".bsrp")) {
                    var worth = await Client.GetWorth(to, bytes);
                    if (!worth.HasValue || !worth.Value.All) {
                        var bsor = Bsrp.ReadSection(bytes, "BSOR");
                        if (bsor != null && bsor.Length > 0) bytes = bsor;
                    }
                }
                var answer = attempt ? await Client.SendAttempt(to, bytes, ending) : await Client.SendScore(to, bytes);
                if (answer.HasValue) {
                    TryDelete(files[i]);
                    Report(new PostState { Step = Step.Sent, Left = left - 1, Score = answer.Value, Attempt = attempt });
                } else if (attempt && answer.Status == 404) {
                    // A server from before attempts
                    TryDelete(files[i]);
                    Report(new PostState { Step = Step.Idle, Left = left - 1, Attempt = attempt });
                } else if (answer.Status == 400 || answer.Status == 413) {
                    try { File.Move(files[i], Path.Combine(Refused, Path.GetFileName(files[i]))); } catch { TryDelete(files[i]); }
                    var refused = Files(Refused);
                    for (int old = 0; old + KeptRefused < refused.Length; old++) TryDelete(refused[old]);
                    Report(new PostState { Step = Step.Refused, Left = left - 1, Message = answer.Error, Attempt = attempt });
                } else {
                    var why = answer.Status == 401 ? "This game is no longer linked. Link it again to post your scores."
                        : answer.Error + (attempt ? " Your attempt is kept and will be sent later." : " Your score is saved and will be posted later.");
                    Report(new PostState { Step = Step.Waiting, Left = left, Message = why, Attempt = attempt });
                    return left;
                }
            }
            return 0;
        }
    }
}
