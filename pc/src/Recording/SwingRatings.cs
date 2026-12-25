// Swing ratings above 1, as BeatLeader records them.
// From beatleader-mod, Source/2_Core/Managers/NoteEnhancer and Source/0_Harmony/InstallersPatches (MIT, see THIRD_PARTY.md).
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace HighSaber.PC.Recording {
    internal static class SwingRatings {
        private class Rating { public bool AlreadyCut; public float Value; }

        private static readonly Dictionary<object, Rating> before = new Dictionary<object, Rating>();
        private static readonly Dictionary<SaberSwingRatingCounter, Rating> after = new Dictionary<SaberSwingRatingCounter, Rating>();

        private static T Field<T>(object of, string name) => Traverse.Create(of).Field(name).GetValue<T>();

        public static void Reset(SaberSwingRatingCounter counter) {
            var movement = Field<object>(counter, "_saberMovementData");
            if (movement != null) before.Remove(movement);
            after.Remove(counter);
        }

        public static void Enhance(CutInfo cut, SaberSwingRatingCounter counter) {
            var movement = Field<object>(counter, "_saberMovementData");
            cut.beforeCutRating = movement != null && before.TryGetValue(movement, out var b) ? Choose(counter.beforeCutRating, b.Value) : counter.beforeCutRating;
            cut.afterCutRating = after.TryGetValue(counter, out var a) ? Choose(counter.afterCutRating, a.Value) : counter.afterCutRating;
        }

        private static float Choose(float real, float unclamped) => real < 1 ? real : Mathf.Max(real, unclamped);

        /// Postfix of SaberMovementData.ComputeSwingRating(bool, float)
        public static void AfterComputeSwingRating(SaberMovementData __instance, bool overrideSegmenAngle, float overrideValue) {
            try { Before(__instance, overrideSegmenAngle, overrideValue); } catch (System.Exception e) { Failed(e); }
        }

        public static void BeforeProcessNewData(SaberSwingRatingCounter __instance) {
            try { MarkCut(__instance); } catch (System.Exception e) { Failed(e); }
        }

        public static void AfterProcessNewData(SaberSwingRatingCounter __instance, BladeMovementDataElement newData, BladeMovementDataElement prevData) {
            try { After(__instance, newData, prevData); } catch (System.Exception e) { Failed(e); }
        }

        private static bool reported;
        private static void Failed(System.Exception e) {
            if (reported) return;
            reported = true;
            Plugin.Log.Warn("Swing ratings above 1 aren't recorded: " + e.Message);
        }

        private static void Before(SaberMovementData __instance, bool overrideSegmenAngle, float overrideValue) {
            var data = Field<BladeMovementDataElement[]>(__instance, "_data");
            if (data == null || data.Length == 0) return;
            int nextAddIndex = Field<int>(__instance, "_nextAddIndex"), validCount = Field<int>(__instance, "_validCount");
            int length = data.Length, index = nextAddIndex - 1;
            if (index < 0) index += length;
            float startTime = data[index].time, time = startTime;
            var segmentNormal1 = data[index].segmentNormal;
            float angleDiff = overrideSegmenAngle ? overrideValue : data[index].segmentAngle;
            float swingRating = SaberSwingRating.BeforeCutStepRating(angleDiff, 0.0f);
            for (int i = 2; startTime - time < 0.4 && i < validCount; ++i) {
                if (--index < 0) index += length;
                var segmentNormal2 = data[index].segmentNormal;
                float normalDiff = Vector3.Angle(segmentNormal2, segmentNormal1);
                if (normalDiff > 90.0) break;
                swingRating += SaberSwingRating.BeforeCutStepRating(data[index].segmentAngle, normalDiff);
                time = data[index].time;
            }
            if (!before.TryGetValue(__instance, out var rating)) before[__instance] = rating = new Rating();
            rating.Value = swingRating;
        }

        /// Prefix of SaberSwingRatingCounter.ProcessNewData
        private static void MarkCut(SaberSwingRatingCounter __instance) {
            if (!after.TryGetValue(__instance, out var rating)) after[__instance] = rating = new Rating();
            rating.AlreadyCut = Field<bool>(__instance, "_notePlaneWasCut");
        }

        /// Postfix of SaberSwingRatingCounter.ProcessNewData
        private static void After(SaberSwingRatingCounter __instance, BladeMovementDataElement newData, BladeMovementDataElement prevData) {
            if (!after.TryGetValue(__instance, out var rating)) return;
            bool rateAfterCut = Field<bool>(__instance, "_rateAfterCut");
            var notePlane = Field<Plane>(__instance, "_notePlane");
            if (!rating.AlreadyCut && !notePlane.SameSide(newData.topPos, prevData.topPos)) {
                var cutTop = Field<Vector3>(__instance, "_cutTopPos");
                var cutBottom = Field<Vector3>(__instance, "_cutBottomPos");
                var afterTop = Field<Vector3>(__instance, "_afterCutTopPos");
                var afterBottom = Field<Vector3>(__instance, "_afterCutBottomPos");
                float angleDiff = Vector3.Angle(cutTop - cutBottom, afterTop - afterBottom);
                if (rateAfterCut) rating.Value = SaberSwingRating.AfterCutStepRating(angleDiff, 0.0f);
            } else {
                var cutPlaneNormal = Field<Vector3>(__instance, "_cutPlaneNormal");
                float normalDiff = Vector3.Angle(newData.segmentNormal, cutPlaneNormal);
                if (rateAfterCut) rating.Value += SaberSwingRating.AfterCutStepRating(newData.segmentAngle, normalDiff);
            }
        }
    }
}
