// Reading single files out of a zip, without a zip library in the core. The plugin sets Open to Ionic.Zip (which BSIPA ships),
// the tests to System.IO.Compression. Every length in a zip may be a lie: a broken entry gives null.
using System;

namespace HighSaber.PC.Server {
    public interface IZipReader {
        /// The bytes of one entry, or null when it is missing, broken, or longer than `longest`
        byte[] Read(string entry, long longest);
        /// What it says it has in it, folders too
        string[] Names();
    }

    public static class Zips {
        /// Opens a zip from its bytes. Set once when the mod starts; null means no zip support, so presets in zips are skipped.
        public static Func<byte[], IZipReader> Open;

        public static bool IsZip(byte[] bytes) => bytes != null && bytes.Length > 1 && bytes[0] == 'P' && bytes[1] == 'K';
    }
}
