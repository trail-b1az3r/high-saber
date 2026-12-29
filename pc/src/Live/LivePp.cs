// What a run is worth so far, for counter mods: the state of the map, the pp at an accuracy, and a way to hear about changes.
// As quest/src/livepp.cpp. On PC the counter mod reads these through the static methods below. Unverified in game.
using System;
using System.Collections.Generic;
using HighSaber.PC.Server;

namespace HighSaber.PC.Live {
    public static class LivePp {
        /// 0: not ranked or not linked, 1: loading, 2: ranked
        public const int None = 0, Loading = 1, Ranked = 2;

        private static int state = None;
        private static PpCurve curve = new PpCurve();
        private static string loaded = "";
        private static int asked;
        private static readonly List<Action> listeners = new List<Action>();

        /// 0: not ranked or not linked, 1: loading, 2: ranked
        public static int HighSaberMapState() => state;

        /// What the run is worth at this accuracy. `failed`: No Fail saved the run, which leaves a tenth.
        public static float HighSaberPp(float accuracy, bool failed) {
            if (state != Ranked) return 0;
            return (float)(curve.At(accuracy) * (failed ? 0.1 : 1));
        }

        /// Called when the state changes. Stays registered.
        public static void HighSaberOnPpChange(Action changed) => listeners.Add(changed);

        private static void Set(int now) {
            state = now;
            foreach (var listener in listeners) listener();
        }

        /// Called on the main thread when a map is started. `wanted` tells the same run apart from one that was left meanwhile.
        internal static void Started(ServerLink server, string hash, string mode, string difficulty, string modifiers) {
            int ask = ++asked;
            var key = server.Address + "/" + hash + "/" + mode + "/" + difficulty + "/" + modifiers;
            if (hash.Length == 0 || !server.Linked) {
                loaded = "";
                Set(None);
                return;
            }
            // The same run again
            if (loaded == key && state == Ranked) { Set(Ranked); return; }
            loaded = key;
            Set(Loading);
            Load(ask, server, hash, mode, difficulty, modifiers, 0);
        }

        /// Stops answers for a run left meanwhile
        internal static void Stopped() {
            asked++;
            loaded = "";
            Set(None);
        }

        private static async void Load(int ask, ServerLink server, string hash, string mode, string difficulty, string modifiers, int tries) {
            var answer = await Server.Client.GetPpCurve(server, hash, mode, difficulty, modifiers);
            if (ask != asked) return;
            // A map nobody has looked at is rated first
            if (answer.HasValue && answer.Value.State == "pending" && tries < 60) {
                await System.Threading.Tasks.Task.Delay(2000);
                if (ask == asked) Load(ask, server, hash, mode, difficulty, modifiers, tries + 1);
                return;
            }
            bool ranked = answer.HasValue && answer.Value.State == "ranked" && answer.Value.Pp.Count > 0;
            if (ranked) curve = answer.Value;
            else loaded = "";
            Set(ranked ? Ranked : None);
        }
    }
}
