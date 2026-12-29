// The modifiers chosen in song select, and a call when they change. As quest/src/ui/modifiers.cpp. Main thread for Chosen.
using System;
using System.Collections.Generic;
using HarmonyLib;
using HighSaber.PC.Recording;
using HighSaber.PC.Server;
using IPA.Utilities.Async;
using UnityEngine;

namespace HighSaber.PC.UI {
    internal static class Modifiers {
        private static readonly List<Action> listeners = new List<Action>();
        private static int changes;

        /// Those that change what a map is worth, such as SF,DA. Main thread.
        public static string Chosen() {
            var model = UnityEngine.Object.FindObjectOfType<PlayerDataModel>();
            var modifiers = model?.playerData?.gameplayModifiers;
            if (modifiers == null) return "";
            return ModifierList.Scoring(Recorder.Modifiers(modifiers, 1));
        }

        public static void OnChange(Action callback) => listeners.Add(callback);

        /// Called a moment after the player switched one, so that several in a row ask the server once
        private static void Changed() {
            int now = ++changes;
            System.Threading.Tasks.Task.Delay(250).ContinueWith(_ => UnityMainThreadTaskScheduler.Factory.StartNew(() => {
                if (now != changes) return;
                foreach (var listener in listeners) {
                    try { listener(); } catch (Exception e) { Plugin.Log.Error(e); }
                }
            }));
        }

        public static void Install(Harmony harmony) {
            try {
                var target = AccessTools.Method(typeof(GameplaySetupViewController), "HandleGameplayModifiersPanelControllerDidChangeGameplayModifiers");
                if (target == null) { Plugin.Log.Warn("Modifier changes aren't seen in this game version"); return; }
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(Modifiers), nameof(AfterChange)));
            } catch (Exception e) {
                Plugin.Log.Error("Modifier changes not patched: " + e.Message);
            }
        }

        private static void AfterChange() => Changed();
    }
}
