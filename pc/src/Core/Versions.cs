// Which mod version is newer, as quest/src/core/update.cpp. Versions are major.minor.build; a version with a "-" in it is an early one.
using System.Collections.Generic;
using System.Globalization;

namespace HighSaber.PC.Server {
    public static class Versions {
        /// The numbers of a version. One without anything after the first three comes after its early versions.
        public static List<long> Numbers(string version) {
            var numbers = new List<long>();
            bool early = false;
            for (int i = 0; i < version.Length && version[i] != '+';) {
                if (version[i] == '-') early = true;
                if (version[i] < '0' || version[i] > '9') { i++; continue; }
                int end = i;
                while (end < version.Length && version[end] >= '0' && version[end] <= '9') end++;
                if (!long.TryParse(version.Substring(i, end - i), NumberStyles.None, CultureInfo.InvariantCulture, out long number)) return new List<long>();
                numbers.Add(number);
                i = end;
            }
            if (!early) numbers.Add(long.MaxValue);
            return numbers;
        }

        public static bool IsNewer(string version, string than) {
            var a = Numbers(version);
            var b = Numbers(than);
            for (int i = 0; i < a.Count && i < b.Count; i++) if (a[i] != b[i]) return a[i] > b[i];
            return a.Count > b.Count;
        }
    }
}
