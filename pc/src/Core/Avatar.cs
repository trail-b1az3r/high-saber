// The avatar the player wears, for the INFO section of a recording (docs/BSRP.md), as quest/src/core/avatar.cpp. Reads files.
using System;
using System.IO;
using System.Security.Cryptography;

namespace HighSaber.PC.Server {
    /// The file's name without its ending, its size and its SHA-256: enough to know the model again, which isn't sent
    public class WornAvatar { public string Name = ""; public long Bytes; public string Sha256 = ""; }

    public static class Avatar {
        private static readonly object reading = new object();
        private static string knownFile = "", knownSha = "";
        private static long knownBytes = -1;
        private static DateTime knownChanged;

        /// From the folder of the CustomAvatars mod: settings.txt has "avatar=" and a file in Avatars, or nothing after it when none is worn
        public static WornAvatar Find(string mod) {
            string name = "";
            try {
                var settings = Path.Combine(mod, "settings.txt");
                if (!File.Exists(settings)) return null;
                foreach (var line in File.ReadAllLines(settings)) if (line.StartsWith("avatar=", StringComparison.Ordinal)) name = line.Substring(7);
            } catch (Exception) { return null; }
            name = name.TrimEnd('\r', ' ');
            if (name.Length == 0 || name.Length > 255 || name.IndexOfAny(new[] { '/', '\\' }) >= 0) return null;
            var file = Path.Combine(mod, "Avatars", name);
            FileInfo info;
            try {
                info = new FileInfo(file);
                if (!info.Exists) return null;
            } catch (Exception) { return null; }
            // Tens of megabytes, and mostly the same ones after every run
            lock (reading) {
                if (knownFile != file || knownBytes != info.Length || knownChanged != info.LastWriteTimeUtc) {
                    knownFile = file;
                    knownBytes = info.Length;
                    knownChanged = info.LastWriteTimeUtc;
                    knownSha = Sha256(file);
                }
                if (knownSha.Length == 0) return null;
                return new WornAvatar { Name = Path.GetFileNameWithoutExtension(file), Bytes = knownBytes, Sha256 = knownSha };
            }
        }

        /// In hex, as sha256sum has it. Empty when the file can't be read.
        public static string Sha256(string file) {
            try {
                using (var stream = File.OpenRead(file))
                using (var sha = SHA256.Create()) {
                    var hash = sha.ComputeHash(stream);
                    var hex = new char[hash.Length * 2];
                    for (int i = 0; i < hash.Length; i++) {
                        hex[i * 2] = "0123456789abcdef"[hash[i] >> 4];
                        hex[i * 2 + 1] = "0123456789abcdef"[hash[i] & 15];
                    }
                    return new string(hex);
                }
            } catch (Exception) {
                return "";
            }
        }
    }
}
