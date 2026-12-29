// Reads zip entries with Ionic.Zip, which BSIPA ships. The core asks for single files only. Game side.
using System;
using System.IO;
using Ionic.Zip;

namespace HighSaber.PC.Server {
    internal sealed class IonicZip : IZipReader {
        private readonly ZipFile zip;

        public IonicZip(byte[] bytes) {
            zip = ZipFile.Read(new MemoryStream(bytes));
        }

        public byte[] Read(string entry, long longest) {
            if (!zip.ContainsEntry(entry)) return null;
            var found = zip[entry];
            if (found.UncompressedSize > longest) return null;
            using (var copy = new MemoryStream()) {
                found.Extract(copy);
                return copy.ToArray();
            }
        }
    }
}
