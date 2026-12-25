using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HighSaber.PC {
    /// BSRP v1 files (docs/BSRP.md): a BSOR and the sections beside it. The same as quest/src/core/bsrp.cpp.
    internal static class Bsrp {
        public static byte[] Write(IList<KeyValuePair<string, byte[]>> sections) {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(Encoding.ASCII.GetBytes("BSRP"));
            w.Write((byte)1);
            w.Write((byte)0);
            w.Write((ushort)sections.Count);
            foreach (var section in sections) {
                if (section.Key.Length != 4) throw new ArgumentException("A section id is 4 letters.");
                var raw = section.Value;
                byte[] packed = null;
                try { packed = Ionic.Zlib.ZlibStream.CompressBuffer(raw); } catch (Exception e) { Plugin.Log.Warn("Not packed: " + e.Message); }
                bool smaller = packed != null && packed.Length < raw.Length;
                w.Write(Encoding.ASCII.GetBytes(section.Key));
                w.Write((byte)(smaller ? 1 : 0));
                w.Write((uint)raw.Length);
                w.Write((uint)(smaller ? packed.Length : raw.Length));
                w.Write(Crc32(raw));
                w.Write(smaller ? packed : raw);
            }
            w.Flush();
            return stream.ToArray();
        }

        public static byte[] Write(params (string id, byte[] data)[] sections) {
            var list = new List<KeyValuePair<string, byte[]>>();
            foreach (var (id, data) in sections) list.Add(new KeyValuePair<string, byte[]>(id, data));
            return Write(list);
        }

        /// The raw bytes of one section. Null when there is none, or it is broken
        public static byte[] ReadSection(byte[] bsrp, string id) {
            const int Head = 17, Most = 64 * 1024 * 1024;
            if (bsrp == null || bsrp.Length < 8 || Encoding.ASCII.GetString(bsrp, 0, 4) != "BSRP") return null;
            for (long at = 8; at + Head <= bsrp.Length;) {
                uint size = BitConverter.ToUInt32(bsrp, (int)at + 5), packed = BitConverter.ToUInt32(bsrp, (int)at + 9);
                long from = at + Head;
                if (packed > bsrp.Length - from) return null;
                if (Encoding.ASCII.GetString(bsrp, (int)at, 4) != id) {
                    at = from + packed;
                    continue;
                }
                var stored = new byte[packed];
                Array.Copy(bsrp, from, stored, 0, packed);
                if (bsrp[at + 4] == 0) return stored;
                if (size > Most) return null;
                try {
                    var raw = Ionic.Zlib.ZlibStream.UncompressBuffer(stored);
                    return raw.Length == size ? raw : null;
                } catch { return null; }
            }
            return null;
        }

        private static uint[] table;

        public static uint Crc32(byte[] bytes) {
            if (table == null) {
                var made = new uint[256];
                for (uint n = 0; n < 256; n++) {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    made[n] = c;
                }
                table = made;
            }
            uint crc = 0xFFFFFFFFu;
            foreach (var b in bytes) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
