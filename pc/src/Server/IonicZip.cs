// Reads zip entries with Ionic.Zip, which BSIPA ships. The core asks for single files only. Game side.
using System;
using System.IO;
using System.Linq;
using System.Text;
using Ionic.Zip;

namespace HighSaber.PC.Server {
    internal sealed class IonicZip : IZipReader {
        private readonly ZipFile zip;

        public IonicZip(byte[] bytes) {
            zip = ZipFile.Read(new MemoryStream(bytes), new ReadOptions { Encoding = Encoding.UTF8 });
        }

        public string[] Names() => zip.EntryFileNames.ToArray();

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
