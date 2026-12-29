// Records where a saber was while a trick mod had thrown or spun it (TRIK, docs/BSRP.md). Game side: the hand's place comes from the
// controller and the offsets recorded at the start of the run; the saber's from its transform.
using System.Collections.Generic;
using HighSaber.PC.Server;
using UnityEngine;

namespace HighSaber.PC.Recording {
    internal class Tricks {
        /// Closer than this, and turned less than this, the saber is where the hand is
        private const float MaxDistance = 0.01f, MaxAngle = 2f;

        private readonly List<TrickStretch>[] done = { new List<TrickStretch>(), new List<TrickStretch>() };
        private readonly TrickStretch[] open = new TrickStretch[2];
        private readonly Pose?[] lastHand = new Pose?[2];
        private readonly float[] lastTime = new float[2];

        /// Where a hand is, in the space of the recording, or null when it can't be known
        public delegate Pose? HandPlace(int side);

        /// Called every frame of the run, after the frame was recorded
        public void Track(float now, Transform leftSaber, Transform rightSaber, HandPlace hand, System.Func<Transform, Pose> local) {
            for (int side = 0; side < 2; side++) {
                var place = hand(side);
                if (place == null) continue;
                var at = local(side == 0 ? leftSaber : rightSaber);
                var handPose = place.Value;
                bool away = Vector3.Distance(at.position, handPose.position) > MaxDistance || Quaternion.Angle(at.rotation, handPose.rotation) > MaxAngle;
                if (away) {
                    // A stretch starts where the hand was, so it can be drawn from there
                    if (open[side] == null) {
                        open[side] = new TrickStretch();
                        if (lastHand[side] != null) Add(open[side], lastTime[side], lastHand[side].Value);
                    }
                    Add(open[side], now, at);
                } else if (open[side] != null) {
                    // And ends where the hand is again
                    Add(open[side], now, handPose);
                    done[side].Add(open[side]);
                    open[side] = null;
                }
                lastHand[side] = handPose;
                lastTime[side] = now;
            }
        }

        /// The section, closing what is still open. Null when nothing was thrown.
        public string Section() {
            for (int side = 0; side < 2; side++) {
                if (open[side] != null) done[side].Add(open[side]);
                open[side] = null;
            }
            return TrickSection.Write(done);
        }

        private static void Add(TrickStretch stretch, float time, Pose pose) {
            stretch.Times.Add(time);
            stretch.Poses.AddRange(new[] {
                pose.position.x, pose.position.y, pose.position.z,
                pose.rotation.x, pose.rotation.y, pose.rotation.z, pose.rotation.w,
            });
        }
    }
}
