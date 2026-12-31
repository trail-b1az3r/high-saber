using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using HighSaber.PC.Server;

/// Zips for the tests, read with the framework's own zip classes (the plugin uses Ionic.Zip)
public static class ZipFixture {
    public static byte[] Make(params (string name, string text)[] entries) {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) {
            foreach (var (name, text) in entries) {
                var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(text);
            }
        }
        return memory.ToArray();
    }

    public static void Install() {
        Zips.Open = bytes => new Reader(bytes);
    }

    private sealed class Reader : IZipReader {
        private readonly ZipArchive zip;
        public Reader(byte[] bytes) { zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read); }
        public string[] Names() { var names = new List<string>(); foreach (var e in zip.Entries) names.Add(e.FullName); return names.ToArray(); }
        public byte[] Read(string entry, long longest) {
            var found = zip.GetEntry(entry);
            if (found == null || found.Length > longest) return null;
            using var stream = found.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
