using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace HighSaber.PC.Recording {
    /// Every patch on its own, so that one the game version doesn't fit leaves the others working
    internal static class Patches {
        public static void Apply(Harmony harmony) {
            Try(harmony, AccessTools.Method(typeof(ScoreController), "LateUpdate"), prefix: nameof(ScoreControllerLateUpdate));
            Try(harmony, AccessTools.Method(typeof(SaberMovementData), "ComputeSwingRating", new[] { typeof(bool), typeof(float) }),
                postfix: nameof(SwingRatings.AfterComputeSwingRating), on: typeof(SwingRatings));
            Try(harmony, AccessTools.Method(typeof(SaberSwingRatingCounter), "ProcessNewData"),
                prefix: nameof(SwingRatings.BeforeProcessNewData), postfix: nameof(SwingRatings.AfterProcessNewData), on: typeof(SwingRatings));
            // 1.40.8 has StandardLevelScenesTransitionSetupDataSO, 1.45.3 the same without SO
            foreach (var name in new[] { "StandardLevelScenesTransitionSetupDataSO", "StandardLevelScenesTransitionSetupData" })
                if (AccessTools.TypeByName(name) is Type solo) Try(harmony, AccessTools.Method(solo, "Finish", new[] { typeof(LevelCompletionResults) }), prefix: nameof(SoloFinish));
            foreach (var name in new[] { "MultiplayerLevelScenesTransitionSetupDataSO", "MultiplayerLevelScenesTransitionSetupData" })
                if (AccessTools.TypeByName(name) is Type multi) Try(harmony, AccessTools.DeclaredMethod(multi, "Finish"), prefix: nameof(MultiplayerFinish));
        }

        private static void Try(Harmony harmony, MethodBase target, string prefix = null, string postfix = null, Type on = null) {
            on ??= typeof(Patches);
            if (target == null) {
                Plugin.Log.Warn($"Not patched: {prefix ?? postfix} has nothing to patch in this game version");
                return;
            }
            try {
                harmony.Patch(target, prefix == null ? null : new HarmonyMethod(AccessTools.Method(on, prefix)), postfix == null ? null : new HarmonyMethod(AccessTools.Method(on, postfix)));
            } catch (Exception e) {
                Plugin.Log.Error($"Not patched: {target.DeclaringType?.Name}.{target.Name}: {e.Message}");
            }
        }

        private static void ScoreControllerLateUpdate(List<float> ____sortedNoteTimesWithoutScoringElements, List<ScoringElement> ____sortedScoringElementsWithoutMultiplier) {
            try { Recorder.Current?.BeforeScoreControllerLateUpdate(____sortedNoteTimesWithoutScoringElements, ____sortedScoringElementsWithoutMultiplier); } catch (Exception e) { Plugin.Log.Error(e); }
        }

        // Before the game moves on, while the run's scene still exists
        private static void SoloFinish(object __instance, LevelCompletionResults __0) {
            try { Recorder.Finished(__0, IsParty(__instance)); } catch (Exception e) { Plugin.Log.Error(e); }
        }

        private static void MultiplayerFinish(object __0) {
            try { MultiplayerFinished(__0); } catch (Exception e) { Plugin.Log.Error(e); }
        }

        private static void MultiplayerFinished(object __0) {
            // localPlayerResultData.multiplayerLevelCompletionResults: only a cleared run of the player's own counts
            var own = Get(Get(__0, "localPlayerResultData"), "multiplayerLevelCompletionResults");
            var reason = Get(own, "playerLevelEndReason")?.ToString() ?? Get(own, "playerLevelEndState")?.ToString();
            if (own == null || (reason != "Cleared" && reason != "SongFinished")) {
                Recorder.Finished(null, true);
                return;
            }
            Recorder.Finished(Get(own, "levelCompletionResults") as LevelCompletionResults, false);
        }

        private static bool IsParty(object setup) => Get(setup, "gameMode")?.ToString() == "Party";

        private static object Get(object from, string name) {
            if (from == null) return null;
            var type = from.GetType();
            if (AccessTools.Field(type, name) is FieldInfo field) return field.GetValue(from);
            if (AccessTools.Property(type, name) is PropertyInfo property) return property.GetValue(from);
            return null;
        }

        /// Scoring that isn't the game's own can't be compared: BS Utils says when a mod turned posting off
        internal static bool ScoringChanged() {
            try {
                var submission = AccessTools.TypeByName("BS_Utils.Gameplay.ScoreSubmission");
                if (submission == null) return false;
                foreach (var name in new[] { "WasDisabled", "Disabled", "ProlongedDisabled" })
                    if (AccessTools.Property(submission, name)?.GetValue(null) is bool off && off) return true;
            } catch (Exception e) {
                Plugin.Log.Debug("BS Utils couldn't be asked: " + e.Message);
            }
            return false;
        }
    }
}
