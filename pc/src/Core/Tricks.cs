// Section TRIK (docs/BSRP.md): where a saber was while a trick mod had thrown or spun it, per hand, as stretches of times and poses.
// Pure: the recorder fills the stretches, this writes them within the limits the server accepts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HighSaber.PC.Server {
    /// One stretch of a saber's own place: its times, and seven numbers a time (position x, y, z and rotation x, y, z, w)
    public class TrickStretch {
        public readonly List<float> Times = new List<float>();
        public readonly List<float> Poses = new List<float>();
    }

    public static class TrickSection {
        public const int MaxStretches = 4000, MaxTimesPerHand = 120000, MaxTimes = 400000;

        /// hands[0] is left, hands[1] right. Null when no stretch is long enough to write.
        public static string Write(IList<TrickStretch>[] hands) {
            var inv = CultureInfo.InvariantCulture;
            var output = new StringBuilder("{");
            int all = 0, written = 0;
            for (int side = 0; side < 2; side++) {
                output.Append(side == 0 ? "\"left\":[" : ",\"right\":[");
                int stretches = 0, times = 0, first = 0;
                foreach (var trick in hands[side]) {
                    // A stretch with fewer than two times is nothing to draw; the rest stop at the limits
                    if (trick.Times.Count < 2) continue;
                    if (stretches >= MaxStretches || times + trick.Times.Count > MaxTimesPerHand || all + trick.Times.Count > MaxTimes) break;
                    if (first++ > 0) output.Append(',');
                    output.Append("{\"t\":[");
                    for (int i = 0; i < trick.Times.Count; i++) output.Append(i > 0 ? "," : "").Append(Number(trick.Times[i], inv));
                    output.Append("],\"p\":[");
                    for (int i = 0; i < trick.Poses.Count; i++) output.Append(i > 0 ? "," : "").Append(Number(trick.Poses[i], inv));
                    output.Append("]}");
                    stretches++;
                    times += trick.Times.Count;
                    all += trick.Times.Count;
                    written++;
                }
                output.Append(']');
            }
            output.Append('}');
            return written == 0 ? null : output.ToString();
        }

        /// Four decimals at most, like the recorder's TRIK section; a number that can't be written is 0
        private static string Number(float value, CultureInfo inv) {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "0";
            return Math.Round(value, 4, MidpointRounding.AwayFromZero).ToString("0.####", inv);
        }
    }
}
